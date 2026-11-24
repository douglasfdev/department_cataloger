using LozefMessageCatalogService.Core.Application.Ports;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LozefMessageCatalogService.Adapter.Workers.Workers;

/// <summary>Moves pending event handoffs from PostgreSQL staging into the MongoDB outbox.</summary>
public sealed class EventHandoffRelay(
    IServiceScopeFactory scopeFactory,
    ILogger<EventHandoffRelay> logger) : BackgroundService
{
    private static readonly TimeSpan Lease = TimeSpan.FromSeconds(30);
    private const int BatchSize = 100;
    private const int MaxAttempts = 10;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var handoffs = scope.ServiceProvider.GetRequiredService<IEventHandoffStore>();
                var mongoOutbox = scope.ServiceProvider.GetRequiredService<IMongoEventOutbox>();

                var owner = $"relay-{Environment.MachineName}-{Guid.NewGuid():N}";
                var batch = await handoffs.ClaimBatchAsync(BatchSize, owner, Lease, stoppingToken);

                if (batch.Count == 0)
                {
                    await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
                    continue;
                }

                foreach (var handoff in batch)
                {
                    if (stoppingToken.IsCancellationRequested) break;

                    var attempts = handoff.Attempts + 1;
                    if (attempts > MaxAttempts)
                    {
                        logger.LogWarning("Event handoff {EventId} exceeded max attempts ({MaxAttempts}), skipping", handoff.EventId, MaxAttempts);
                        continue;
                    }

                    var evt = new OutboundEvent(
                        handoff.EventId,
                        handoff.ContactId,
                        handoff.Sequence,
                        handoff.EventType,
                        handoff.SchemaVersion,
                        handoff.OccurredAt,
                        handoff.CorrelationId,
                        handoff.CausationId,
                        handoff.Payload,
                        handoff.PayloadHash);

                    var outcome = await mongoOutbox.UpsertInsertOnlyAsync(evt, stoppingToken);
                    if (outcome == MongoWriteOutcome.Inserted || outcome == MongoWriteOutcome.AlreadyPresent)
                    {
                        await handoffs.MarkTransferredAsync(handoff.EventId, owner, stoppingToken);
                    }
                    else
                    {
                        logger.LogWarning("Hash conflict for event {EventId}, will retry", handoff.EventId);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error in EventHandoffRelay");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }
}