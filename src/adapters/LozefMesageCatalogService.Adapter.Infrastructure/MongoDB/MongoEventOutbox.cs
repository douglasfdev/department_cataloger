using System.Text.Json;
using LozefMessageCatalogService.Core.Application.Ports;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;

namespace LozefMesageCatalogService.Adapter.Infrastructure.MongoDB;

public sealed class CatalogEventDocument
{
    [BsonId]
    public Guid Id { get; set; }
    public Guid ContactId { get; set; }
    public long Sequence { get; set; }
    public string Type { get; set; } = string.Empty;
    public int SchemaVersion { get; set; }
    public DateTime OccurredAt { get; set; }
    public Guid CorrelationId { get; set; }
    public Guid? CausationId { get; set; }
    public BsonDocument Payload { get; set; } = new();
    public string PayloadHash { get; set; } = string.Empty;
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

public sealed class MongoEventOutbox(IMongoDatabase database) : IMongoEventOutbox
{
    private IMongoCollection<CatalogEventDocument> Collection =>
        database.GetCollection<CatalogEventDocument>("catalog_events");

    public async Task<MongoWriteOutcome> UpsertInsertOnlyAsync(OutboundEvent evt, CancellationToken ct)
    {
        var payload = BsonDocument.Parse(evt.Payload.GetRawText());
        var hash = Hash(evt.Payload.GetRawText());

        var existing = await Collection.Find(d => d.Id == evt.EventId).FirstOrDefaultAsync(ct);
        if (existing is not null)
            return string.Equals(existing.PayloadHash, hash, StringComparison.Ordinal)
                ? MongoWriteOutcome.AlreadyPresent
                : MongoWriteOutcome.HashConflict;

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
            ExpiresAt = evt.OccurredAt.AddDays(90),
            Delivery = new DeliveryDocument { Status = "pending", NextAttemptAt = DateTime.UtcNow }
        };

        try
        {
            await Collection.InsertOneAsync(doc, new InsertOneOptions(), ct);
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
        var filter = Builders<CatalogEventDocument>.Filter.And(
            Builders<CatalogEventDocument>.Filter.Eq(d => d.Delivery.Status, "pending"),
            Builders<CatalogEventDocument>.Filter.Or(
                Builders<CatalogEventDocument>.Filter.Eq(d => d.Delivery.NextAttemptAt, null),
                Builders<CatalogEventDocument>.Filter.Lte(d => d.Delivery.NextAttemptAt, nowUtc)));

        var docs = await Collection.Find(filter).Limit(batchSize).ToListAsync(ct);
        var claimed = new List<MongoOutboxRecord>();

        foreach (var doc in docs)
        {
            var cas = Builders<CatalogEventDocument>.Filter.And(
                Builders<CatalogEventDocument>.Filter.Eq(d => d.Id, doc.Id),
                Builders<CatalogEventDocument>.Filter.Eq(d => d.Delivery.Status, "pending"));

            var update = Builders<CatalogEventDocument>.Update
                .Set(d => d.Delivery.Status, "leased")
                .Set(d => d.Delivery.LeaseOwner, leaseOwner)
                .Set(d => d.Delivery.LeaseUntil, nowUtc.Add(lease));

            var result = await Collection.UpdateOneAsync(cas, update, cancellationToken: ct);
            if (result.ModifiedCount == 1)
            {
                claimed.Add(new MongoOutboxRecord(
                    doc.Id, doc.ContactId, (ulong)doc.Sequence, doc.Type, doc.SchemaVersion, doc.OccurredAt,
                    doc.CorrelationId, doc.CausationId,
                    JsonSerializer.Deserialize<JsonElement>(doc.Payload.ToJson()),
                    doc.PayloadHash, doc.Delivery.Attempts));
            }
        }

        return claimed;
    }

    public async Task MarkHandedOffAsync(Guid eventId, string leaseOwner, CancellationToken ct)
    {
        var filter = Builders<CatalogEventDocument>.Filter.And(
            Builders<CatalogEventDocument>.Filter.Eq(d => d.Id, eventId),
            Builders<CatalogEventDocument>.Filter.Eq(d => d.Delivery.LeaseOwner, leaseOwner));

        var update = Builders<CatalogEventDocument>.Update
            .Set(d => d.Delivery.Status, "handedOff")
            .Set(d => d.Delivery.HandedOffAt, DateTime.UtcNow)
            .Set(d => d.Delivery.LeaseOwner, (string?)null)
            .Set(d => d.Delivery.LeaseUntil, (DateTime?)null);

        await Collection.UpdateOneAsync(filter, update, cancellationToken: ct);
    }

    public async Task RescheduleAsync(Guid eventId, string leaseOwner, DateTime nextAttemptUtc, int attempts, CancellationToken ct)
    {
        var filter = Builders<CatalogEventDocument>.Filter.Eq(d => d.Id, eventId);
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
        var filter = Builders<CatalogEventDocument>.Filter.Eq(d => d.Id, eventId);
        var update = Builders<CatalogEventDocument>.Update
            .Set(d => d.Delivery.Status, "suspended")
            .Set(d => d.Delivery.LeaseOwner, (string?)null)
            .Set(d => d.Delivery.LeaseUntil, (DateTime?)null);
        await Collection.UpdateOneAsync(filter, update, cancellationToken: ct);
    }

    public async Task<int> PurgeBeforeAsync(DateTime beforeUtc, CancellationToken ct)
    {
        var filter = Builders<CatalogEventDocument>.Filter.And(
            Builders<CatalogEventDocument>.Filter.Lt(d => d.ExpiresAt, beforeUtc),
            Builders<CatalogEventDocument>.Filter.Ne(d => d.Delivery.Status, "pending"),
            Builders<CatalogEventDocument>.Filter.Ne(d => d.Delivery.Status, "leased"));
        var result = await Collection.DeleteManyAsync(filter, ct);
        return (int)result.DeletedCount;
    }

    private static string Hash(string payload)
        => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(payload)));
}

public sealed class MongoEventHistory(IMongoDatabase database) : IEventHistory
{
    private IMongoCollection<CatalogEventDocument> Collection =>
        database.GetCollection<CatalogEventDocument>("catalog_events");

    public async Task<HistoryPage> GetAsync(Guid contactId, int pageSize, ulong? afterSequence, CancellationToken ct)
    {
        var filter = Builders<CatalogEventDocument>.Filter.Eq(d => d.ContactId, contactId);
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