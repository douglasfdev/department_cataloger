using LozefMessageCatalogService.Core.Application.Ports;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LozefMessageCatalogService.Adapter.Workers.Workers;

/// <summary>
/// Transfers due MongoDB outbox events to the transport at least once by publishing
/// EventDocumentReference via Wolverine. A durable receipt and the enqueue share one
/// PostgreSQL transaction (Wolverine outbox + TransportHandoffReceipts); MongoDB is
/// marked handedOff only after that commit.
/// </summary>
public sealed class MongoOutboxDispatcher(
    IServiceScopeFactory scopeFactory,
    ILogger<MongoOutboxDispatcher> logger) : BackgroundService
{
    private static readonly TimeSpan Lease = TimeSpan.FromSeconds(30);
    private const int BatchSize = 50;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var mongoOutbox = scope.ServiceProvider.GetRequiredService<IMongoEventOutbox>();
                var receipts = scope.ServiceProvider.GetRequiredService<ITransportOutbox>();
                var publisher = scope.ServiceProvider.GetRequiredService<IEventReferencePublisher>();
                var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

                var owner = $"dispatcher-{Environment.MachineName}-{Guid.NewGuid():N}";
                var now = DateTime.UtcNow;
                var batch = await mongoOutbox.ClaimBatchAsync(BatchSize, owner, Lease, now, stoppingToken);

                if (batch.Count == 0)
                {
                    await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
                    continue;
                }

                foreach (var record in batch)
                {
                    if (stoppingToken.IsCancellationRequested) break;

                    var receiptExists = await receipts.ReceiptExistsAsync(record.EventId, stoppingToken);
                    if (receiptExists)
                    {
                        await mongoOutbox.MarkHandedOffAsync(record.EventId, owner, stoppingToken);
                        continue;
                    }

                    // Build reference (no payload - consumer retrieves from MongoDB by eventId)
                    var reference = new EventDocumentReference(
                        EventId: record.EventId,
                        EventType: record.EventType,
                        SchemaVersion: record.SchemaVersion,
                        StoreAlias: "catalog_events",
                        CorrelationId: record.CorrelationId,
                        CausationId: record.CausationId,
                        PayloadHash: record.PayloadHash,
                        Route: record.EventType); // Route by event type, resolved by topology config

                    await unitOfWork.BeginTransactionAsync(stoppingToken);
                    try
                    {
                        // Publish reference via Wolverine (enqueues in Wolverine's PostgreSQL outbox)
                        await publisher.PublishAsync(reference, stoppingToken);

                        // Record transport receipt in same transaction
                        await receipts.RecordReceiptAsync(record.EventId, record.PayloadHash, stoppingToken);

                        await unitOfWork.CommitAsync(stoppingToken);

                        // Only mark handedOff after successful commit
                        await mongoOutbox.MarkHandedOffAsync(record.EventId, owner, stoppingToken);
                    }
                    catch
                    {
                        await unitOfWork.RollbackAsync(stoppingToken);
                        throw;
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error in MongoOutboxDispatcher");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }
}