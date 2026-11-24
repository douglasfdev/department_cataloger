using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Application.UseCases;
using LozefMessageCatalogService.Core.Domain.Common;
using LozefMessageCatalogService.Core.Domain.Contacts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LozefMessageCatalogService.Adapter.Workers.Workers;

/// <summary>
/// Durable scheduler for classification operations. Recovers expired leases and applies the
/// bounded retry policy (initial + 3 retries with backoff and jitter).
/// </summary>
public sealed class ProcessingScheduler(
    IServiceScopeFactory scopeFactory,
    ILogger<ProcessingScheduler> logger) : BackgroundService
{
    private static readonly TimeSpan Lease = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(120);
    private static readonly TimeSpan[] RetryDelays =
    {
        TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60)
    };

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

                    await RecoverOperation(ops, operation, DateTime.UtcNow, stoppingToken);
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
        IProcessingOperationRepository ops,
        ProcessingOperation op,
        DateTime now,
        CancellationToken ct)
    {
        // Another worker may have recovered it between the batch read and this reload.
        if (!op.IsLeaseExpired(now))
            return;

        var version = op.Version;
        var leaseOwner = op.LeaseOwner ?? $"scheduler-{Environment.MachineName}";

        if (op.IsDeadlineExceeded(now))
        {
            op.Fail(leaseOwner, op.FencingToken, version, "deadline_exceeded", "Processing deadline exceeded.");
            await PersistRecoveryAsync(ops, op, version, ct);
            return;
        }

        if (op.AttemptCount >= RetryDelays.Length)
        {
            logger.LogWarning(
                "Operation {OperationId} for contact {ContactId} exceeded max retries",
                op.Id, op.ContactId);

            op.Fail(leaseOwner, op.FencingToken, version, "max_retries_exceeded", "Maximum retry attempts exceeded.");
            await PersistRecoveryAsync(ops, op, version, ct);
            return;
        }

        var delay = RetryDelays[op.AttemptCount];
        var jitter = TimeSpan.FromSeconds(Random.Shared.NextDouble() * delay.TotalSeconds * 0.2);
        var nextAttemptAt = now + delay + jitter;

        op.RecordAttempt(op.AttemptCount + 1, nextAttemptAt, "lease_expired", "Lease expired, scheduling retry.");
        await PersistRecoveryAsync(ops, op, version, ct);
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

        var contactRepo = scope.ServiceProvider.GetRequiredService<IContactRepository>();
        var contact = await contactRepo.GetByIdAsync(op.ContactId, ct);
        if (contact is null)
        {
            logger.LogWarning("Contact {ContactId} not found for operation {OperationId}", op.ContactId, op.Id);
            return;
        }

        try
        {
            // Claim the operation and persist the lease/fencing token before doing any work.
            // The version read here is the compare-and-set precondition for the claim.
            var leaseOwner = $"scheduler-{Environment.MachineName}-{Guid.NewGuid():N}";
            var now = DateTime.UtcNow;
            var leaseUntil = now + Lease;

            var expectedVersion = op.Version;
            var fencingToken = op.Claim(leaseOwner, leaseUntil, now, Deadline);

            if (!await ops.TryUpdateAsync(op, expectedVersion, ct))
            {
                logger.LogInformation("Operation {OperationId} was claimed by another worker.", op.Id);
                return;
            }

            var operationVersion = op.Version;

            // Execute classification. The AI call runs outside any database transaction and the
            // fencing token guards the final write.
            await classifier.ExecuteAsync(op.ContactId, op.Generation, leaseOwner, fencingToken, operationVersion, ct);
        }
        catch (DomainException ex) when (ex.Code == "operation_lease_active")
        {
            logger.LogInformation("Operation {OperationId} already has an active lease.", op.Id);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Classification failed for operation {OperationId}", op.Id);
            // The lease will expire and the retry policy will pick the operation up again.
        }
    }
}
