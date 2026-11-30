using LozefMesageCatalogService.Adapter.Infrastructure.Configuration;
using LozefMesageCatalogService.Adapter.Infrastructure.Messaging;
using LozefMesageCatalogService.Adapter.Infrastructure.MongoDB;
using LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL;
using LozefMessageCatalogService.Core.Application.Ports;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Wolverine.EntityFrameworkCore;

namespace LozefMessageCatalogService.Adapter.Workers.Workers;

/// <summary>
/// Transfers due MongoDB outbox events to the transport at least once by publishing
/// EventDocumentReference via Wolverine's EF Core outbox. A durable receipt and the
/// enqueue share one EF Core transaction; MongoDB is marked handedOff only after commit.
/// No orphan receipt on rollback.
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
                var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
                var outbox = scope.ServiceProvider.GetRequiredService<IDbContextOutbox>();
                var topology = scope.ServiceProvider.GetRequiredService<IOptions<MessagingTopologyOptions>>();

                var owner = $"dispatcher-{Environment.MachineName}-{Guid.NewGuid():N}";
                var now = DateTime.UtcNow;
                var batch = await mongoOutbox.ClaimBatchAsync(BatchSize, owner, Lease, now, stoppingToken);

                if (batch.Count == 0)
                {
                    await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
                    continue;
                }

                // Build all references first (outside transaction)
                var references = new List<(MongoOutboxRecord Record, EventDocumentReference Reference)>();
                foreach (var record in batch)
                {
                    var routeName = ResolveRouteName(record.EventType, topology.Value);
                    if (string.IsNullOrEmpty(routeName))
                    {
                        logger.LogWarning("No route for event type {EventType}, suspending event {EventId}", record.EventType, record.EventId);
                        await mongoOutbox.SuspendAsync(record.EventId, owner, $"No route for event type {record.EventType}", stoppingToken);
                        continue;
                    }

                    var route = topology.Value.Routes.FirstOrDefault(r => string.Equals(r.Name, routeName, StringComparison.OrdinalIgnoreCase));
                    var exchange = route?.Exchange ?? "catalog.events";
                    var routingKey = route?.RoutingKey ?? record.EventType.ToLowerInvariant();

                    // Resolve destination queue from bindings (exchange + routing key)
                    var binding = topology.Value.Bindings.FirstOrDefault(b =>
                        string.Equals(b.Exchange, exchange, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(b.RoutingKey, routingKey, StringComparison.OrdinalIgnoreCase));
                    var queueName = binding?.Queue ?? "unrouted";

                    logger.LogInformation(
                        "PUBLISHING event {EventId} ({EventType}) to RabbitMQ: exchange={Exchange}, routingKey={RoutingKey}, queue={Queue}, route={Route}",
                        record.EventId, record.EventType, exchange, routingKey, queueName, routeName);

                    var reference = new EventDocumentReference(
                        EventId: record.EventId,
                        EventType: record.EventType,
                        SchemaVersion: record.SchemaVersion,
                        StoreAlias: MongoEventDocumentStore.DefaultStoreAlias,
                        CorrelationId: record.CorrelationId,
                        CausationId: record.CausationId,
                        PayloadHash: record.PayloadHash,
                        Route: routeName);

                    references.Add((record, reference));
                }

                if (references.Count == 0)
                {
                    await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
                    continue;
                }

                // Single EF Core transaction: enroll, publish all references, record receipts, save.
                // This follows the proven pattern from WolverineEfOutboxTransactionTests.
                await using var tx = await db.Database.BeginTransactionAsync(stoppingToken);
                try
                {
                    outbox.Enroll(db);

                    foreach (var (record, reference) in references)
                    {
                        // Check receipt existence (reads within same transaction scope)
                        var receiptExists = await receipts.ReceiptExistsAsync(record.EventId, stoppingToken);
                        if (receiptExists)
                        {
                            var existing = await db.TransportHandoffReceipts
                                .AsNoTracking()
                                .FirstOrDefaultAsync(r => r.EventId == record.EventId, stoppingToken);

                            if (existing is not null && !string.Equals(existing.PayloadHash, record.PayloadHash, StringComparison.Ordinal))
                            {
                                logger.LogWarning("Hash conflict on receipt for event {EventId}, suspending", record.EventId);
                                await mongoOutbox.SuspendAsync(record.EventId, owner, "Receipt hash conflict", stoppingToken);
                                continue;
                            }
                            // Same receipt already recorded — will mark handedOff after commit
                            continue;
                        }

                        // Enqueue reference in Wolverine's PostgreSQL spool
                        stoppingToken.ThrowIfCancellationRequested();
                        logger.LogDebug("Publishing event {EventId} to Wolverine outbox (route: {Route})", record.EventId, reference.Route);
                        await outbox.PublishAsync(reference);

                        // Record transport receipt in same EF transaction
                        await receipts.RecordReceiptAsync(record.EventId, record.PayloadHash, stoppingToken);
                    }

                    // Commit both business data (receipts) and Wolverine outbox envelopes atomically
                    await db.SaveChangesAsync(stoppingToken);
                    await tx.CommitAsync(stoppingToken);
                }
                catch
                {
                    await tx.RollbackAsync(stoppingToken);
                    throw;
                }

                // Release persisted envelopes to sending agents only AFTER commit. If this
                // fails, Wolverine's durable spool still owns delivery; never roll back a committed tx.
                logger.LogInformation("Flushing {Count} outbox messages to RabbitMQ transport", references.Count);
                await outbox.FlushOutgoingMessagesAsync();
                logger.LogInformation("Successfully flushed {Count} messages to RabbitMQ", references.Count);

                // Only mark handedOff after successful commit (outside transaction)
                foreach (var (record, reference) in references)
                {
                    var receiptExists = await receipts.ReceiptExistsAsync(record.EventId, stoppingToken);
                    if (receiptExists)
                    {
                        var existing = await db.TransportHandoffReceipts
                            .AsNoTracking()
                            .FirstOrDefaultAsync(r => r.EventId == record.EventId, stoppingToken);

                        if (existing is not null && !string.Equals(existing.PayloadHash, record.PayloadHash, StringComparison.Ordinal))
                        {
                            // Already suspended above
                            continue;
                        }
                        await mongoOutbox.MarkHandedOffAsync(record.EventId, owner, stoppingToken);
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

    private static string? ResolveRouteName(string eventType, MessagingTopologyOptions topology)
    {
        // Find route by EventType (matching the topology's Route.EventType)
        var route = topology.Routes.FirstOrDefault(r =>
            string.Equals(r.EventType, eventType, StringComparison.OrdinalIgnoreCase));
        return route?.Name;
    }
}
