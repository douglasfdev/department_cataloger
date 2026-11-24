using LozefMesageCatalogService.Adapter.Infrastructure.MongoDB;
using LozefMessageCatalogService.Core.Application.Ports;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LozefMessageCatalogService.Adapter.Workers.Workers;

/// <summary>
/// Moves pending event handoffs from PostgreSQL staging into the MongoDB document store.
/// Uses generic IEventDocumentStore with majority write concern; marks handoff transferred
/// only after successful insert. Claim/lease is atomic via PostgreSQL transaction.
/// On hash conflict, handoff is suspended and will not be retried blindly.
/// </summary>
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
                var documentStore = scope.ServiceProvider.GetRequiredService<IEventDocumentStore>();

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
                        logger.LogWarning("Event handoff {EventId} exceeded max attempts ({MaxAttempts}), suspending", handoff.EventId, MaxAttempts);
                        await handoffs.SuspendAsync(handoff.EventId, owner, "Max attempts exceeded", stoppingToken);
                        continue;
                    }

                    // Build metadata for document store
                    var metadata = new EventDocumentMetadata(
                        EventType: handoff.EventType,
                        SchemaVersion: handoff.SchemaVersion,
                        CorrelationId: handoff.CorrelationId,
                        CausationId: handoff.CausationId,
                        StoreAlias: MongoEventDocumentStore.DefaultStoreAlias,
                        ContactId: handoff.ContactId,
                        Sequence: (int)handoff.Sequence,
                        OccurredAt: handoff.OccurredAt);

                    // Insert into MongoDB with majority write concern
                    var outcome = await documentStore.StoreAsync(
                        handoff.EventId,
                        metadata,
                        handoff.Payload,
                        stoppingToken);

                    if (outcome == DocumentStoreOutcome.Inserted || outcome == DocumentStoreOutcome.AlreadyPresent)
                    {
                        await handoffs.MarkTransferredAsync(handoff.EventId, owner, stoppingToken);
                    }
                    else if (outcome == DocumentStoreOutcome.HashConflict)
                    {
                        logger.LogWarning("Hash conflict for event {EventId} during relay, suspending handoff", handoff.EventId);
                        await handoffs.SuspendAsync(handoff.EventId, owner, "Hash conflict with existing document", stoppingToken);
                    }
                    else
                    {
                        logger.LogWarning("Unexpected store outcome {Outcome} for event {EventId}", outcome, handoff.EventId);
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