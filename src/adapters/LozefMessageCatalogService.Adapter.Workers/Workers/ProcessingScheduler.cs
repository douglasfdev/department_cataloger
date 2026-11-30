using System.Text.Json;
using LozefMessageCatalogService.Core.Application.Common;
using LozefMessageCatalogService.Core.Application.Policies;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Application.UseCases;
using LozefMessageCatalogService.Core.Domain.Common;
using LozefMessageCatalogService.Core.Domain.Contacts;
using LozefMessageCatalogService.Core.Domain.Events;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LozefMessageCatalogService.Adapter.Workers.Workers;

/// <summary>
/// Durable scheduler for classification operations. Recovers expired leases and applies the
/// bounded retry policy (initial + 3 retries with backoff and jitter) defined by
/// <see cref="OperationalPolicy.Default"/> v1.
/// </summary>
public sealed class ProcessingScheduler(
    IServiceScopeFactory scopeFactory,
    ILogger<ProcessingScheduler> logger) : BackgroundService
{
    private static readonly TimeSpan Lease = TimeSpan.FromSeconds(30);
    private static readonly OperationalPolicy Policy = OperationalPolicy.Default;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                IReadOnlyList<ProcessingOperation> expiredLeases;
                IReadOnlyList<ProcessingOperation> due;

                // Read the work batch in a short-lived scope. Each operation is then processed in
                // its own scope so a lost compare-and-set cannot poison the rest of the batch.
                using (var readScope = scopeFactory.CreateScope())
                {
                    var ops = readScope.ServiceProvider.GetRequiredService<IProcessingOperationRepository>();
                    var now = DateTime.UtcNow;

                    expiredLeases = await ops.GetExpiredLeasesAsync(now, 100, stoppingToken);
                    due = await ops.GetPendingAsync(now, 100, stoppingToken);
                }

                foreach (var candidate in expiredLeases)
                {
                    if (stoppingToken.IsCancellationRequested) break;

                    using var scope = scopeFactory.CreateScope();
                    var ops = scope.ServiceProvider.GetRequiredService<IProcessingOperationRepository>();

                    var operation = await ops.GetByGenerationAsync(
                        candidate.ContactId, candidate.Stage, candidate.Generation, stoppingToken);
                    if (operation is null) continue;

                    await RecoverOperation(scope, ops, operation, DateTime.UtcNow, stoppingToken);
                }

                foreach (var candidate in due)
                {
                    if (stoppingToken.IsCancellationRequested) break;

                    using var scope = scopeFactory.CreateScope();
                    var ops = scope.ServiceProvider.GetRequiredService<IProcessingOperationRepository>();

                    var operation = await ops.GetByGenerationAsync(
                        candidate.ContactId, candidate.Stage, candidate.Generation, stoppingToken);
                    if (operation is null) continue;

                    var classifier = scope.ServiceProvider.GetRequiredService<ClassifyContact>();
                    await ExecuteClassification(scope, ops, classifier, operation, stoppingToken);
                }

                if (expiredLeases.Count == 0 && due.Count == 0)
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error in ProcessingScheduler");
                await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
            }
        }
    }

    /// <summary>
    /// Reschedules an operation whose lease expired, or terminally fails it once the retry budget
    /// or the processing deadline is exhausted. Every mutation is persisted with the version that
    /// was read so a concurrent recovery cannot silently overwrite the schedule.
    /// </summary>
    private async Task RecoverOperation(
        IServiceScope scope,
        IProcessingOperationRepository ops,
        ProcessingOperation op,
        DateTime now,
        CancellationToken ct)
    {
        // Another worker may have recovered it between the batch read and this reload.
        if (!op.IsLeaseExpired(now))
            return;

        var occurrences = scope.ServiceProvider.GetRequiredService<IOperationalOccurrenceStore>();
        var handoffs = scope.ServiceProvider.GetRequiredService<IEventHandoffStore>();

        var version = op.Version;
        var leaseOwner = op.LeaseOwner ?? $"scheduler-{Environment.MachineName}";

        if (op.IsDeadlineExceeded(now))
        {
            op.Fail(leaseOwner, op.FencingToken, version, "deadline_exceeded", "Processing deadline exceeded.");
            await PersistRecoveryAsync(ops, op, version, ct);
            await occurrences.AppendAsync(
                op.ContactId, ToOperationalStage(op.Stage), OperationalKind.Failed, now,
                op.Id, safeReasonCode: "deadline_exceeded", ct: ct);
            
            await PublishProcessingFailedAsync(handoffs, op, "deadline_exceeded", "Processing deadline exceeded.", now, ct);
            return;
        }

        if (op.AttemptCount >= Policy.MaxAttempts - 1)
        {
            logger.LogWarning(
                "Operation {OperationId} for contact {ContactId} exceeded max retries",
                op.Id, op.ContactId);

            op.Fail(leaseOwner, op.FencingToken, version, "max_retries_exceeded", "Maximum retry attempts exceeded.");
            await PersistRecoveryAsync(ops, op, version, ct);
            await occurrences.AppendAsync(
                op.ContactId, ToOperationalStage(op.Stage), OperationalKind.Failed, now,
                op.Id, safeReasonCode: "max_retries_exceeded", ct: ct);
            
            await PublishProcessingFailedAsync(handoffs, op, "max_retries_exceeded", "Maximum retry attempts exceeded.", now, ct);
            return;
        }

        var delayIndex = Math.Min(op.AttemptCount, Policy.RetryDelays.Count - 1);
        var delay = Policy.RetryDelays[delayIndex];
        var jitter = TimeSpan.FromSeconds(Random.Shared.NextDouble() * delay.TotalSeconds * 0.2);
        var nextAttemptAt = now + delay + jitter;

        op.RecordAttempt(op.AttemptCount + 1, nextAttemptAt, "lease_expired", "Lease expired, scheduling retry.");
        await PersistRecoveryAsync(ops, op, version, ct);
        await occurrences.AppendAsync(
            op.ContactId, ToOperationalStage(op.Stage), OperationalKind.RetryScheduled, now,
            op.Id, safeReasonCode: "transient_failure", ct: ct);
    }

    private async Task PersistRecoveryAsync(
        IProcessingOperationRepository ops,
        ProcessingOperation op,
        ulong expectedVersion,
        CancellationToken ct)
    {
        if (!await ops.TryUpdateAsync(op, expectedVersion, ct))
        {
            logger.LogInformation(
                "Operation {OperationId} was updated concurrently while recovering; schedule left to the winner.",
                op.Id);
        }
    }

    private async Task ExecuteClassification(
        IServiceScope scope,
        IProcessingOperationRepository ops,
        ClassifyContact classifier,
        ProcessingOperation op,
        CancellationToken ct)
    {
        if (op.Status != ProcessingStatus.Pending)
            return; // already claimed or completed by another worker

        // Check max retries BEFORE attempting classification (covers both expired leases and due retries)
        if (op.AttemptCount >= Policy.MaxAttempts)
        {
            logger.LogWarning(
                "Operation {OperationId} for contact {ContactId} exceeded max retries ({MaxAttempts})",
                op.Id, op.ContactId, Policy.MaxAttempts);

            var handoffs = scope.ServiceProvider.GetRequiredService<IEventHandoffStore>();
            var occurrencesStore = scope.ServiceProvider.GetRequiredService<IOperationalOccurrenceStore>();
            var nowUtc = DateTime.UtcNow;

            // Claim the operation first (sets status to Running), then Fail it
            var leaseOwnerForFail = $"scheduler-{Environment.MachineName}-{Guid.NewGuid():N}";
            var leaseUntilForFail = nowUtc + Lease;
            var versionForFail = op.Version;
            var fencingTokenForFail = op.Claim(leaseOwnerForFail, leaseUntilForFail, nowUtc, Policy.GenerationDeadline);

            if (await ops.TryUpdateAsync(op, versionForFail, ct))
            {
                op.Fail(leaseOwnerForFail, fencingTokenForFail, op.Version, "max_retries_exceeded", "Maximum retry attempts exceeded.");
                await PersistRecoveryAsync(ops, op, op.Version, ct);
                await occurrencesStore.AppendAsync(
                    op.ContactId, ToOperationalStage(op.Stage), OperationalKind.Failed, nowUtc,
                    op.Id, safeReasonCode: "max_retries_exceeded", ct: ct);

                await PublishProcessingFailedAsync(handoffs, op, "max_retries_exceeded", "Maximum retry attempts exceeded.", nowUtc, ct);
            }
            else
            {
                logger.LogInformation("Operation {OperationId} was claimed by another worker during max-retries handling.", op.Id);
            }
            return;
        }

        var contactRepo = scope.ServiceProvider.GetRequiredService<IContactRepository>();
        var contact = await contactRepo.GetByIdAsync(op.ContactId, ct);
        if (contact is null)
        {
            logger.LogWarning("Contact {ContactId} not found for operation {OperationId}", op.ContactId, op.Id);
            return;
        }

        var attempts = scope.ServiceProvider.GetRequiredService<IProcessingAttemptStore>();
        var occurrences = scope.ServiceProvider.GetRequiredService<IOperationalOccurrenceStore>();

        // Claim the operation and persist the lease/fencing token before doing any work.
        // The version read here is the compare-and-set precondition for the claim.
        var leaseOwner = $"scheduler-{Environment.MachineName}-{Guid.NewGuid():N}";
        var now = DateTime.UtcNow;
        var leaseUntil = now + Lease;

        var expectedVersion = op.Version;
        var fencingToken = op.Claim(leaseOwner, leaseUntil, now, Policy.GenerationDeadline);

        if (!await ops.TryUpdateAsync(op, expectedVersion, ct))
        {
            logger.LogInformation("Operation {OperationId} was claimed by another worker.", op.Id);
            return;
        }

        var operationVersion = op.Version;

        // Create attempt record ONCE before execution (success or failure)
        var attempt = await attempts.CreateAsync(
            op.Id, op.AttemptCount + 1, fencingToken, now, ct: ct);

        try
        {
            // Execute classification. The AI call runs outside any database transaction and the
            // fencing token guards the final write.
            await classifier.ExecuteAsync(op.ContactId, op.Generation, leaseOwner, fencingToken, operationVersion, ct);

            await attempts.CompleteAsync(attempt.Id, AttemptOutcome.Succeeded, DateTime.UtcNow, ct: ct);
        }
        catch (DomainException ex) when (ex.Code == "operation_lease_active")
        {
            logger.LogInformation("Operation {OperationId} already has an active lease.", op.Id);
            // Don't mark attempt as failed - another worker has the lease
            await attempts.CompleteAsync(attempt.Id, AttemptOutcome.Failed, DateTime.UtcNow, ct: ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutdown (or a cancelled batch) is not a classification failure. Do not record an
            // interruption or schedule a retry; the lease expires and another node recovers it.
            logger.LogInformation(
                "Classification for operation {OperationId} was cancelled before completion.", op.Id);
            await attempts.CompleteAsync(attempt.Id, AttemptOutcome.Failed, DateTime.UtcNow, ct: ct);
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Classification failed for operation {OperationId}", op.Id);

            await occurrences.AppendAsync(
                op.ContactId, OperationalStage.Classify, OperationalKind.Interrupted, DateTime.UtcNow,
                op.Id, safeReasonCode: "transient_failure", ct: ct);

            // Record the attempt failure so retry policy works correctly
            // This increments AttemptCount and sets NextAttemptAt for the retry scheduler
            op.RecordAttempt(op.AttemptCount + 1, now + Policy.RetryDelays[0], "transient_failure", ex.Message);

            expectedVersion = op.Version;
            if (await ops.TryUpdateAsync(op, expectedVersion, ct))
            {
                await attempts.CompleteAsync(attempt.Id, AttemptOutcome.Failed, DateTime.UtcNow, ct: ct);
            }
            // The lease will expire and the retry policy will pick the operation up again.
        }
    }

    private static OperationalStage ToOperationalStage(ProcessingStage stage) => stage switch
    {
        ProcessingStage.Classify => OperationalStage.Classify,
        ProcessingStage.Dispatch => OperationalStage.Dispatch,
        _ => OperationalStage.Classify
    };

    private static async Task PublishProcessingFailedAsync(
        IEventHandoffStore handoffs,
        ProcessingOperation op,
        string reasonCode,
        string reason,
        DateTime now,
        CancellationToken ct)
    {
        var sequence = GetNextSequenceForContact(op.ContactId);
        var evt = BuildProcessingFailedEvent(op.ContactId, sequence, op.Id, reasonCode, reason, now);
        await handoffs.CreatePendingAsync(evt, ct);
    }

    private static ulong GetNextSequenceForContact(Guid contactId)
    {
        // For simplicity, use a timestamp-based sequence. In production, this should be
        // fetched from the event store to ensure monotonicity.
        return (ulong)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    }

    private static OutboundEvent BuildProcessingFailedEvent(
        Guid contactId,
        ulong sequence,
        Guid operationId,
        string reasonCode,
        string reason,
        DateTime now)
    {
        var payload = new
        {
            contactId,
            operationId,
            reasonCode,
            reason,
            stage = "Classify"
        };
        return new OutboundEvent(
            EventId: Guid.NewGuid(),
            ContactId: contactId,
            Sequence: sequence,
            EventType: "ProcessingFailed",
            SchemaVersion: CatalogEvent.CurrentSchemaVersion,
            OccurredAt: now,
            CorrelationId: contactId,
            CausationId: operationId,
            Payload: JsonSerializer.SerializeToElement(payload),
            PayloadHash: string.Empty);
    }
}