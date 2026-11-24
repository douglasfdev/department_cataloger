using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Application.UseCases;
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
                using var scope = scopeFactory.CreateScope();
                var ops = scope.ServiceProvider.GetRequiredService<IProcessingOperationRepository>();
                var classifier = scope.ServiceProvider.GetRequiredService<ClassifyContact>();

                var leaseOwner = $"scheduler-{Environment.MachineName}-{Guid.NewGuid():N}";
                var now = DateTime.UtcNow;

                // Recover expired leases
                var expiredLeases = await ops.GetExpiredLeasesAsync(now, 100, stoppingToken);

                foreach (var op in expiredLeases)
                {
                    if (stoppingToken.IsCancellationRequested) break;

                    var attemptCount = op.AttemptCount;
                    if (attemptCount >= RetryDelays.Length)
                    {
                        logger.LogWarning("Operation {OperationId} for contact {ContactId} exceeded max retries", op.Id, op.ContactId);
                        continue;
                    }

                    var delay = RetryDelays[attemptCount];
                    var jitter = TimeSpan.FromSeconds(Random.Shared.NextDouble() * delay.TotalSeconds * 0.2);
                    var nextAttemptAt = now + delay + jitter;

                    // Update the operation with new schedule
                    op.RecordAttempt(attemptCount + 1, nextAttemptAt, "lease_expired", "Lease expired, scheduling retry");
                    await ops.TryUpdateAsync(op, op.Version, stoppingToken);
                }

                // Get due operations
                var due = await ops.GetPendingAsync(now, 100, stoppingToken);

                foreach (var op in due)
                {
                    if (stoppingToken.IsCancellationRequested) break;

                    await ExecuteClassification(scope, classifier, op, stoppingToken);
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

    private async Task ExecuteClassification(IServiceScope scope, ClassifyContact classifier, ProcessingOperation op, CancellationToken ct)
    {
        var contactRepo = scope.ServiceProvider.GetRequiredService<IContactRepository>();
        var contact = await contactRepo.GetByIdAsync(op.ContactId, ct);
        if (contact is null)
        {
            logger.LogWarning("Contact {ContactId} not found for operation {OperationId}", op.ContactId, op.Id);
            return;
        }

        try
        {
            // Claim the operation
            var leaseOwner = $"scheduler-{Environment.MachineName}-{Guid.NewGuid():N}";
            var leaseUntil = DateTime.UtcNow + Lease;
            var fencingToken = op.Claim(leaseOwner, leaseUntil, DateTime.UtcNow, Deadline);
            var operationVersion = op.Version;

            await scope.ServiceProvider.GetRequiredService<IProcessingOperationRepository>().TryUpdateAsync(op, operationVersion, ct);

            // Execute classification
            await classifier.ExecuteAsync(op.ContactId, op.Generation, leaseOwner, fencingToken, operationVersion, ct);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Classification failed for operation {OperationId}", op.Id);
            // The classifier handles failures internally via the operation
        }
    }
}