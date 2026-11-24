using System.Text.Json;
using LozefMessageCatalogService.Core.Application.Ports;
using MongoDB.Bson;
using MongoDB.Bson.IO;
using MongoDB.Driver;

namespace LozefMesageCatalogService.Adapter.Infrastructure.MongoDB;

/// <summary>
/// Generic MongoDB document store for event documents.
/// Insert-only with idempotent upsert, _id = eventId (UUID), majority write concern, hash comparison.
/// Accepts DTOs and JsonElement; never resolves CLR types from messages.
/// </summary>
public sealed class MongoEventDocumentStore(IMongoDatabase database) : IEventDocumentStore
{
    private const string CollectionName = "catalog_events";

    private IMongoCollection<BsonDocument> Collection =>
        database.GetCollection<BsonDocument>(CollectionName);

    public async Task<DocumentStoreOutcome> StoreAsync<T>(
        Guid eventId,
        EventDocumentMetadata metadata,
        T payload,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(metadata.StoreAlias);
        ArgumentException.ThrowIfNullOrWhiteSpace(metadata.EventType);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(metadata.SchemaVersion);

        var payloadElement = SerializePayload(payload);
        var hash = ComputeHash(payloadElement);

        var filter = Builders<BsonDocument>.Filter.Eq("_id", eventId);
        var existing = await Collection.Find(filter).FirstOrDefaultAsync(ct);

        if (existing is not null)
        {
            var existingHash = existing.GetValue("payloadHash", "").AsString;
            return string.Equals(existingHash, hash, StringComparison.Ordinal)
                ? DocumentStoreOutcome.AlreadyPresent
                : DocumentStoreOutcome.HashConflict;
        }

        var document = new BsonDocument
        {
            ["_id"] = BsonValue.Create(eventId),
            ["contactId"] = BsonValue.Create(metadata.CorrelationId),
            ["sequence"] = 0,
            ["type"] = metadata.EventType,
            ["schemaVersion"] = metadata.SchemaVersion,
            ["occurredAt"] = DateTime.UtcNow,
            ["correlationId"] = BsonValue.Create(metadata.CorrelationId),
            ["causationId"] = metadata.CausationId.HasValue ? BsonValue.Create(metadata.CausationId.Value) : BsonNull.Value,
            ["payload"] = payloadElement,
            ["payloadHash"] = hash,
            ["expiresAt"] = DateTime.UtcNow.AddDays(90),
            ["delivery"] = new BsonDocument
            {
                ["status"] = "pending",
                ["route"] = BsonNull.Value,
                ["attempts"] = 0,
                ["nextAttemptAt"] = BsonNull.Value,
                ["leaseOwner"] = BsonNull.Value,
                ["leaseUntil"] = BsonNull.Value,
                ["handedOffAt"] = BsonNull.Value
            },
            ["storeAlias"] = metadata.StoreAlias
        };

        var options = new InsertOneOptions { BypassDocumentValidation = false };
        var writeConcern = WriteConcern.WMajority;

        try
        {
            await Collection.WithWriteConcern(writeConcern).InsertOneAsync(document, options, ct);
            return DocumentStoreOutcome.Inserted;
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            var race = await Collection.Find(filter).FirstOrDefaultAsync(ct);
            if (race is not null)
            {
                var raceHash = race.GetValue("payloadHash", "").AsString;
                return string.Equals(raceHash, hash, StringComparison.Ordinal)
                    ? DocumentStoreOutcome.AlreadyPresent
                    : DocumentStoreOutcome.HashConflict;
            }
            throw;
        }
    }

    public async Task<EventDocument<T>?> GetAsync<T>(
        string storeAlias,
        Guid eventId,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storeAlias);

        var filter = Builders<BsonDocument>.Filter.And(
            Builders<BsonDocument>.Filter.Eq("_id", eventId),
            Builders<BsonDocument>.Filter.Eq("storeAlias", storeAlias));

        var doc = await Collection.Find(filter).FirstOrDefaultAsync(ct);
        if (doc is null)
            return null;

        var payloadBson = doc.GetValue("payload", new BsonDocument());
        var payload = DeserializePayload<T>(payloadBson);

        return new EventDocument<T>(
            EventId: doc["_id"].AsGuid,
            Metadata: new EventDocumentMetadata(
                EventType: doc["type"].AsString,
                SchemaVersion: doc["schemaVersion"].AsInt32,
                CorrelationId: doc["correlationId"].AsGuid,
                CausationId: doc["causationId"].IsBsonNull ? null : doc["causationId"].AsGuid,
                StoreAlias: doc["storeAlias"].AsString),
            Payload: payload,
            ContentHash: doc["payloadHash"].AsString,
            StoredAt: doc["occurredAt"].ToUniversalTime(),
            Sequence: (int)doc["sequence"].AsInt64);
    }

    private static BsonDocument SerializePayload<T>(T payload)
    {
        if (payload is JsonElement je)
        {
            return BsonDocument.Parse(je.GetRawText());
        }

        var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = false
        });
        return BsonDocument.Parse(json);
    }

    private static T DeserializePayload<T>(BsonValue bson)
    {
        var json = bson.ToJson();

        if (typeof(T) == typeof(JsonElement))
        {
            return (T)(object)JsonDocument.Parse(json).RootElement;
        }

        return JsonSerializer.Deserialize<T>(json, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true
        }) ?? throw new InvalidOperationException($"Failed to deserialize payload to {typeof(T).Name}");
    }

    private static string ComputeHash(BsonDocument payload)
    {
        var json = payload.ToJson();
        byte[] bytes = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(json));
        return Convert.ToHexStringLower(bytes);
    }
}