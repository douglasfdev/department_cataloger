using System.Text.Json;
using LozefMessageCatalogService.Core.Application.Ports;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Bson.Serialization.Serializers;
using MongoDB.Driver;

namespace LozefMesageCatalogService.Adapter.Infrastructure.MongoDB;

public sealed class CatalogEventDocument
{
    [BsonId]
    public Guid Id { get; set; }
    public Guid? ContactId { get; set; }
    public long Sequence { get; set; }
    public string Type { get; set; } = string.Empty;
    public int SchemaVersion { get; set; }
    public DateTime OccurredAt { get; set; }
    public Guid CorrelationId { get; set; }
    public Guid? CausationId { get; set; }
    public BsonDocument Payload { get; set; } = new();
    public string PayloadHash { get; set; } = string.Empty;
    public string StoreAlias { get; set; } = MongoEventDocumentStore.DefaultStoreAlias;
    public DateTime? ExpiresAt { get; set; }
    public DeliveryDocument Delivery { get; set; } = new();
}

public sealed class DeliveryDocument
{
    public string Status { get; set; } = "pending";
    public string? Route { get; set; }
    public int Attempts { get; set; }
    public DateTime? NextAttemptAt { get; set; }
    public DateTime? LeaseUntil { get; set; }
    public string? LeaseOwner { get; set; }
    public DateTime? HandedOffAt { get; set; }
}

public sealed class MongoEventOutbox(
    IMongoDatabase database,
    Microsoft.Extensions.Options.IOptions<LozefMesageCatalogService.Adapter.Infrastructure.Configuration.MessagingTopologyOptions>? topology = null) : IMongoEventOutbox
{
    private static readonly string DefaultCollection = MongoEventDocumentStore.DefaultCollectionName;

    static MongoEventOutbox()
    {
        // Idempotent Standard Guid representation for this process.
        BsonSerializer.TryRegisterSerializer(new GuidSerializer(GuidRepresentation.Standard));
    }

    private Task? _ensureIndexes;

    private string ResolveCollection() => topology?.Value?.Stores?.TryGetValue("catalog-handoff", out var store) == true
        && !string.IsNullOrWhiteSpace(store.Collection) ? store.Collection : DefaultCollection;

    private IMongoCollection<CatalogEventDocument> Collection =>
        database.GetCollection<CatalogEventDocument>(ResolveCollection());

    private Task EnsureIndexesAsync()
        => _ensureIndexes ??= CreateIndexesAsync();

    private async Task CreateIndexesAsync()
    {
        var unique = new CreateIndexModel<CatalogEventDocument>(
            Builders<CatalogEventDocument>.IndexKeys
                .Ascending(d => d.ContactId)
                .Ascending(d => d.Sequence),
            new CreateIndexOptions<CatalogEventDocument>
            {
                Name = "ux_catalog_events_contact_sequence",
                Unique = true,
                PartialFilterExpression = new BsonDocument("ContactId", new BsonDocument("$exists", true))
            });

        var claim = new CreateIndexModel<CatalogEventDocument>(
            Builders<CatalogEventDocument>.IndexKeys
                .Ascending(d => d.Delivery.Status)
                .Ascending(d => d.Delivery.NextAttemptAt),
            new CreateIndexOptions<CatalogEventDocument> { Name = "ix_catalog_events_delivery_status_next" });

        await Collection.Indexes.CreateManyAsync([unique, claim]);
    }

    public async Task<MongoWriteOutcome> UpsertInsertOnlyAsync(OutboundEvent evt, CancellationToken ct)
    {
        await EnsureIndexesAsync();

        var payload = BsonDocument.Parse(evt.Payload.GetRawText());
        var hash = EventDocumentHashing.Compute(payload);

        var existing = await Collection.Find(d => d.Id == evt.EventId).FirstOrDefaultAsync(ct);
        if (existing is not null)
        {
            // Never overwrite an existing envelope; only confirm identity+type+schema+hash.
            if (!string.Equals(existing.Type, evt.EventType, StringComparison.Ordinal)
                || existing.SchemaVersion != evt.SchemaVersion)
            {
                return MongoWriteOutcome.HashConflict;
            }

            return string.Equals(existing.PayloadHash, hash, StringComparison.Ordinal)
                ? MongoWriteOutcome.AlreadyPresent
                : MongoWriteOutcome.HashConflict;
        }

        var doc = new CatalogEventDocument
        {
            Id = evt.EventId,
            ContactId = evt.ContactId,
            Sequence = (long)evt.Sequence,
            Type = evt.EventType,
            SchemaVersion = evt.SchemaVersion,
            OccurredAt = evt.OccurredAt,
            CorrelationId = evt.CorrelationId,
            CausationId = evt.CausationId,
            Payload = payload,
            PayloadHash = hash,
            StoreAlias = MongoEventDocumentStore.DefaultStoreAlias,
            ExpiresAt = evt.OccurredAt.AddDays(90),
            Delivery = new DeliveryDocument { Status = "pending", NextAttemptAt = DateTime.UtcNow }
        };

        try
        {
            // Majority acknowledgement required before considering the document durable.
            await Collection.WithWriteConcern(WriteConcern.WMajority)
                .InsertOneAsync(doc, new InsertOneOptions(), ct);
            return MongoWriteOutcome.Inserted;
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            var race = await Collection.Find(d => d.Id == evt.EventId).FirstOrDefaultAsync(ct);
            return race is not null && string.Equals(race.PayloadHash, hash, StringComparison.Ordinal)
                ? MongoWriteOutcome.AlreadyPresent
                : MongoWriteOutcome.HashConflict;
        }
    }

    public async Task<IReadOnlyList<MongoOutboxRecord>> ClaimBatchAsync(
        int batchSize, string leaseOwner, TimeSpan lease, DateTime nowUtc, CancellationToken ct)
    {
        await EnsureIndexesAsync();

        // Pending documents and expired leases are eligible. Handed-off documents are terminal.
        var filter = Builders<CatalogEventDocument>.Filter.And(
            Builders<CatalogEventDocument>.Filter.Ne(d => d.Delivery.Status, "handedOff"),
            Builders<CatalogEventDocument>.Filter.Ne(d => d.Delivery.Status, "suspended"),
            Builders<CatalogEventDocument>.Filter.Or(
                Builders<CatalogEventDocument>.Filter.Eq(d => d.Delivery.Status, "pending"),
                Builders<CatalogEventDocument>.Filter.And(
                    Builders<CatalogEventDocument>.Filter.Eq(d => d.Delivery.Status, "leased"),
                    Builders<CatalogEventDocument>.Filter.Lte(d => d.Delivery.LeaseUntil, nowUtc))),
            Builders<CatalogEventDocument>.Filter.Or(
                Builders<CatalogEventDocument>.Filter.Eq(d => d.Delivery.NextAttemptAt, null),
                Builders<CatalogEventDocument>.Filter.Lte(d => d.Delivery.NextAttemptAt, nowUtc)));

        var docs = await Collection.Find(filter).Limit(batchSize).ToListAsync(ct);
        var claimed = new List<MongoOutboxRecord>();

        foreach (var doc in docs)
        {
            // Compare-and-set on the observed status/lease: only one worker can win a document.
            var cas = Builders<CatalogEventDocument>.Filter.And(
                Builders<CatalogEventDocument>.Filter.Eq(d => d.Id, doc.Id),
                Builders<CatalogEventDocument>.Filter.Eq(d => d.Delivery.Status, doc.Delivery.Status),
                Builders<CatalogEventDocument>.Filter.Eq(d => d.Delivery.LeaseOwner, doc.Delivery.LeaseOwner),
                Builders<CatalogEventDocument>.Filter.Eq(d => d.Delivery.LeaseUntil, doc.Delivery.LeaseUntil));

            var update = Builders<CatalogEventDocument>.Update
                .Set(d => d.Delivery.Status, "leased")
                .Set(d => d.Delivery.LeaseOwner, leaseOwner)
                .Set(d => d.Delivery.LeaseUntil, nowUtc.Add(lease))
                .Inc(d => d.Delivery.Attempts, 1);

            var result = await Collection.UpdateOneAsync(cas, update, cancellationToken: ct);
            if (result.ModifiedCount == 1)
            {
                claimed.Add(new MongoOutboxRecord(
                    doc.Id, doc.ContactId ?? Guid.Empty, (ulong)doc.Sequence, doc.Type, doc.SchemaVersion, doc.OccurredAt,
                    doc.CorrelationId, doc.CausationId,
                    JsonSerializer.Deserialize<JsonElement>(doc.Payload.ToJson(EventDocumentHashing.WriterSettings)),
                    doc.PayloadHash, doc.Delivery.Attempts + 1));
            }
        }

        return claimed;
    }

    public async Task MarkHandedOffAsync(Guid eventId, string leaseOwner, CancellationToken ct)
    {
        await EnsureIndexesAsync();

        var filter = Builders<CatalogEventDocument>.Filter.And(
            Builders<CatalogEventDocument>.Filter.Eq(d => d.Id, eventId),
            Builders<CatalogEventDocument>.Filter.Eq(d => d.Delivery.LeaseOwner, leaseOwner),
            Builders<CatalogEventDocument>.Filter.Ne(d => d.Delivery.Status, "handedOff"));

        var update = Builders<CatalogEventDocument>.Update
            .Set(d => d.Delivery.Status, "handedOff")
            .Set(d => d.Delivery.HandedOffAt, DateTime.UtcNow)
            .Set(d => d.Delivery.LeaseOwner, (string?)null)
            .Set(d => d.Delivery.LeaseUntil, (DateTime?)null);

        await Collection.UpdateOneAsync(filter, update, cancellationToken: ct);
    }

    public async Task RescheduleAsync(Guid eventId, string leaseOwner, DateTime nextAttemptUtc, int attempts, CancellationToken ct)
    {
        await EnsureIndexesAsync();

        var filter = Builders<CatalogEventDocument>.Filter.And(
            Builders<CatalogEventDocument>.Filter.Eq(d => d.Id, eventId),
            Builders<CatalogEventDocument>.Filter.Eq(d => d.Delivery.LeaseOwner, leaseOwner),
            Builders<CatalogEventDocument>.Filter.Ne(d => d.Delivery.Status, "handedOff"));

        var update = Builders<CatalogEventDocument>.Update
            .Set(d => d.Delivery.Status, "pending")
            .Set(d => d.Delivery.Attempts, attempts)
            .Set(d => d.Delivery.NextAttemptAt, nextAttemptUtc)
            .Set(d => d.Delivery.LeaseOwner, (string?)null)
            .Set(d => d.Delivery.LeaseUntil, (DateTime?)null);
        await Collection.UpdateOneAsync(filter, update, cancellationToken: ct);
    }

    public async Task SuspendAsync(Guid eventId, string leaseOwner, string reason, CancellationToken ct)
    {
        await EnsureIndexesAsync();

        var filter = Builders<CatalogEventDocument>.Filter.And(
            Builders<CatalogEventDocument>.Filter.Eq(d => d.Id, eventId),
            Builders<CatalogEventDocument>.Filter.Eq(d => d.Delivery.LeaseOwner, leaseOwner),
            Builders<CatalogEventDocument>.Filter.Ne(d => d.Delivery.Status, "handedOff"));

        var update = Builders<CatalogEventDocument>.Update
            .Set(d => d.Delivery.Status, "suspended")
            .Set(d => d.Delivery.LeaseOwner, (string?)null)
            .Set(d => d.Delivery.LeaseUntil, (DateTime?)null);
        await Collection.UpdateOneAsync(filter, update, cancellationToken: ct);
    }

    public async Task<int> PurgeBeforeAsync(DateTime beforeUtc, CancellationToken ct)
    {
        await EnsureIndexesAsync();

        var filter = Builders<CatalogEventDocument>.Filter.And(
            Builders<CatalogEventDocument>.Filter.Lt(d => d.ExpiresAt, beforeUtc),
            Builders<CatalogEventDocument>.Filter.Ne(d => d.Delivery.Status, "pending"),
            Builders<CatalogEventDocument>.Filter.Ne(d => d.Delivery.Status, "leased"),
            Builders<CatalogEventDocument>.Filter.Ne(d => d.Delivery.Status, "handedOff"));
        var result = await Collection.DeleteManyAsync(filter, ct);
        return (int)result.DeletedCount;
    }
}

public sealed class MongoEventHistory(IMongoDatabase database) : IEventHistory
{
    private IMongoCollection<CatalogEventDocument> Collection =>
        database.GetCollection<CatalogEventDocument>(MongoEventDocumentStore.DefaultCollectionName);

    public async Task<HistoryPage> GetAsync(Guid contactId, int pageSize, ulong? afterSequence, CancellationToken ct)
    {
        var filter = Builders<CatalogEventDocument>.Filter.Eq(d => d.ContactId, (Guid?)contactId);
        if (afterSequence is not null)
            filter &= Builders<CatalogEventDocument>.Filter.Gt(d => d.Sequence, (long)afterSequence.Value);

        var docs = await Collection.Find(filter)
            .SortBy(d => d.Sequence)
            .Limit(pageSize + 1)
            .ToListAsync(ct);

        bool hasMore = docs.Count > pageSize;
        if (hasMore) docs.RemoveAt(docs.Count - 1);

        var items = docs.Select(d => new HistoryEntry(
            d.Id, d.Type, (ulong)d.Sequence, d.OccurredAt,
            JsonSerializer.Deserialize<JsonElement>(d.Payload.ToJson()))).ToList();

        ulong? next = hasMore && items.Count > 0 ? items[^1].Sequence : null;

        // Pending if there is a gap between the highest contiguous sequence and observed max.
        long max = await Collection.Find(d => d.ContactId == contactId)
            .SortByDescending(d => d.Sequence).Limit(1).Project(d => d.Sequence).FirstOrDefaultAsync(ct);

        bool pending = max > (items.Count == 0 ? 0 : (long)items[^1].Sequence) + (hasMore ? 1 : 0)
                       && !hasMore;

        return new HistoryPage(items, next, pending);
    }
}