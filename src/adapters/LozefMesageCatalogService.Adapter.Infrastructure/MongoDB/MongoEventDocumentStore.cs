using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LozefMesageCatalogService.Adapter.Infrastructure.Configuration;
using LozefMessageCatalogService.Core.Application.Ports;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Bson.IO;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Conventions;
using MongoDB.Bson.Serialization.Serializers;
using MongoDB.Driver;

namespace LozefMesageCatalogService.Adapter.Infrastructure.MongoDB;

/// <summary>
/// Generic MongoDB document store for event documents.
/// Insert-only with idempotent insert, _id = eventId (UUID), majority write concern, hash comparison.
/// Accepts DTOs and JsonElement; never resolves CLR types from messages.
/// </summary>
public sealed class MongoEventDocumentStore : IEventDocumentStore
{
    /// <summary>Canonical, internally trusted store alias for the business event collection.</summary>
    public const string DefaultStoreAlias = "catalog-events";

    /// <summary>Collection used when the canonical alias is not explicitly configured.</summary>
    public const string DefaultCollectionName = "catalog_events";

    private readonly IMongoDatabase _database;
    private readonly IMongoClient _client;
    private readonly MessagingTopologyOptions _topology;
    private readonly ConcurrentDictionary<string, Task> _indexes = new(StringComparer.Ordinal);

    public MongoEventDocumentStore(
        IMongoClient client,
        IMongoDatabase database,
        IOptions<MessagingTopologyOptions> topologyOptions)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _database = database ?? throw new ArgumentNullException(nameof(database));
        _topology = topologyOptions?.Value ?? new MessagingTopologyOptions();

        // Register Standard Guid representation serializer (idempotent)
        BsonSerializer.TryRegisterSerializer(new GuidSerializer(GuidRepresentation.Standard));
    }

    public async Task<DocumentStoreOutcome> StoreAsync<T>(
        Guid eventId,
        EventDocumentMetadata metadata,
        T payload,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        if (eventId == Guid.Empty)
            throw new ArgumentException("eventId must be a non-empty UUID.", nameof(eventId));
        ArgumentException.ThrowIfNullOrWhiteSpace(metadata.StoreAlias);
        ArgumentException.ThrowIfNullOrWhiteSpace(metadata.EventType);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(metadata.SchemaVersion);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(metadata.Sequence);
        if (metadata.CorrelationId == Guid.Empty)
            throw new ArgumentException("correlationId must be a non-empty UUID.", nameof(metadata));

        var collection = ResolveCollection(metadata.StoreAlias);
        await EnsureIndexesAsync(metadata.StoreAlias, collection);

        var payloadDocument = SerializePayload(payload);
        var hash = EventDocumentHashing.Compute(payloadDocument);
        var occurredAt = (metadata.OccurredAt ?? DateTime.UtcNow).ToUniversalTime();

        var filter = Builders<BsonDocument>.Filter.Eq("_id", eventId);
        var existing = await collection.Find(filter).FirstOrDefaultAsync(ct);
        if (existing is not null)
            return CompareExisting(existing, metadata, hash);

        var document = new BsonDocument
        {
            ["_id"] = new BsonBinaryData(eventId, GuidRepresentation.Standard),
            ["ContactId"] = metadata.ContactId.HasValue
                ? new BsonBinaryData(metadata.ContactId.Value, GuidRepresentation.Standard)
                : BsonNull.Value,
            ["Sequence"] = (long)metadata.Sequence,
            ["Type"] = metadata.EventType,
            ["SchemaVersion"] = metadata.SchemaVersion,
            ["OccurredAt"] = occurredAt,
            ["CorrelationId"] = new BsonBinaryData(metadata.CorrelationId, GuidRepresentation.Standard),
            ["CausationId"] = metadata.CausationId.HasValue
                ? new BsonBinaryData(metadata.CausationId.Value, GuidRepresentation.Standard)
                : BsonNull.Value,
            ["Payload"] = payloadDocument,
            ["PayloadHash"] = hash,
            ["StoreAlias"] = metadata.StoreAlias,
            ["ExpiresAt"] = occurredAt.AddDays(90),
            ["Delivery"] = new BsonDocument
            {
                ["Status"] = "pending",
                ["Route"] = BsonNull.Value,
                ["Attempts"] = 0,
                ["NextAttemptAt"] = BsonNull.Value,
                ["LeaseOwner"] = BsonNull.Value,
                ["LeaseUntil"] = BsonNull.Value,
                ["HandedOffAt"] = BsonNull.Value
            }
        };

        try
        {
            // Majority acknowledgement is required before the caller treats the document as durable.
            await collection.WithWriteConcern(WriteConcern.WMajority)
                .InsertOneAsync(document, new InsertOneOptions { BypassDocumentValidation = false }, ct);
            return DocumentStoreOutcome.Inserted;
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            // Another writer won the insert race: never overwrite, compare instead.
            var race = await collection.Find(filter).FirstOrDefaultAsync(ct);
            if (race is null)
                throw;

            return CompareExisting(race, metadata, hash);
        }
    }

    public async Task<EventDocument<T>?> GetAsync<T>(
        string storeAlias,
        Guid eventId,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storeAlias);
        if (eventId == Guid.Empty)
            throw new ArgumentException("eventId must be a non-empty UUID.", nameof(eventId));

        var collection = ResolveCollection(storeAlias);
        var doc = await collection
            .Find(Builders<BsonDocument>.Filter.Eq("_id", eventId))
            .FirstOrDefaultAsync(ct);

        if (doc is null)
            return null;

        // The collection is resolved from the trusted alias; a mismatching stored alias is a
        // cross-store confusion attempt and must not be returned.
        if (doc.TryGetValue("StoreAlias", out var storedAlias)
            && !storedAlias.IsBsonNull
            && !string.Equals(storedAlias.AsString, storeAlias, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var payloadBson = doc.GetValue("Payload", new BsonDocument()).AsBsonDocument;
        var storedHash = doc.GetValue("PayloadHash", BsonValue.Create(string.Empty)).AsString;
        var recomputed = EventDocumentHashing.Compute(payloadBson);
        if (!string.Equals(storedHash, recomputed, StringComparison.Ordinal))
            throw new InvalidOperationException($"Event document {eventId} failed integrity verification.");

        var sequence = doc.GetValue("Sequence", BsonValue.Create(1L)).ToInt64();
        if (sequence < 1 || sequence > int.MaxValue)
            throw new InvalidOperationException($"Event document {eventId} has an invalid sequence.");

        var schemaVersion = doc.GetValue("SchemaVersion", BsonValue.Create(1)).ToInt32();
        if (schemaVersion < 1)
            throw new InvalidOperationException($"Event document {eventId} has an invalid schemaVersion.");

        var occurredAtBson = doc.GetValue("OccurredAt", BsonDateTime.Create(DateTime.UtcNow));
        var occurredAt = (occurredAtBson.IsBsonDateTime ? occurredAtBson.AsBsonDateTime : BsonDateTime.Create(DateTime.UtcNow)).ToUniversalTime();

        var metadata = new EventDocumentMetadata(
            EventType: doc.GetValue("Type", BsonValue.Create(string.Empty)).AsString,
            SchemaVersion: schemaVersion,
            CorrelationId: doc.GetValue("CorrelationId", new BsonBinaryData(Guid.Empty, GuidRepresentation.Standard)).AsGuid,
            CausationId: doc.TryGetValue("CausationId", out var causation) && !causation.IsBsonNull
                ? causation.AsGuid
                : null,
            StoreAlias: storeAlias,
            ContactId: doc.TryGetValue("ContactId", out var contact) && !contact.IsBsonNull
                ? contact.AsGuid
                : null,
            Sequence: (int)sequence,
            OccurredAt: occurredAt);

        return new EventDocument<T>(
            EventId: doc["_id"].AsGuid,
            Metadata: metadata,
            Payload: DeserializePayload<T>(payloadBson),
            ContentHash: storedHash,
            StoredAt: occurredAt,
            Sequence: (int)sequence);
    }

    private DocumentStoreOutcome CompareExisting(
        BsonDocument existing,
        EventDocumentMetadata metadata,
        string incomingHash)
    {
        var existingType = existing.GetValue("Type", BsonValue.Create(string.Empty)).AsString;
        var existingSchema = existing.GetValue("SchemaVersion", BsonValue.Create(0)).ToInt32();
        var existingHash = existing.GetValue("PayloadHash", BsonValue.Create(string.Empty)).AsString;

        // Incompatible type/schema for the same identity fails without overwriting the envelope.
        if (!string.Equals(existingType, metadata.EventType, StringComparison.Ordinal)
            || existingSchema != metadata.SchemaVersion)
        {
            return DocumentStoreOutcome.HashConflict;
        }

        return string.Equals(existingHash, incomingHash, StringComparison.Ordinal)
            ? DocumentStoreOutcome.AlreadyPresent
            : DocumentStoreOutcome.HashConflict;
    }

    private IMongoCollection<BsonDocument> ResolveCollection(string storeAlias)
    {
        string collectionName;
        string? databaseName = null;

        if (_topology.Stores.TryGetValue(storeAlias, out var store)
            && !string.IsNullOrWhiteSpace(store.Collection))
        {
            collectionName = store.Collection;
            databaseName = store.Database;
        }
        else if (string.Equals(storeAlias, DefaultStoreAlias, StringComparison.OrdinalIgnoreCase))
        {
            collectionName = DefaultCollectionName;
        }
        else if (string.Equals(storeAlias, "catalog-handoff", StringComparison.OrdinalIgnoreCase)
            && _topology.Stores.TryGetValue("catalog-handoff", out var handoffStore)
            && !string.IsNullOrWhiteSpace(handoffStore.Collection))
        {
            collectionName = handoffStore.Collection;
            databaseName = handoffStore.Database;
        }
        else
        {
            // storeAlias is an internal allowlist key. It must never resolve an arbitrary collection.
            throw new InvalidOperationException($"Unknown document store alias '{storeAlias}'.");
        }

        var database = string.IsNullOrWhiteSpace(databaseName)
                       || string.Equals(databaseName, _database.DatabaseNamespace.DatabaseName, StringComparison.Ordinal)
            ? _database
            : _client.GetDatabase(databaseName);

        return database.GetCollection<BsonDocument>(collectionName);
    }

    private Task EnsureIndexesAsync(string storeAlias, IMongoCollection<BsonDocument> collection)
        => _indexes.GetOrAdd($"{collection.Database.DatabaseNamespace.DatabaseName}/{collection.CollectionNamespace.CollectionName}",
            _ => CreateIndexesAsync(collection));

    private static async Task CreateIndexesAsync(IMongoCollection<BsonDocument> collection)
    {
        var uniqueKeys = new BsonDocument
        {
            ["ContactId"] = 1,
            ["Sequence"] = 1
        };

        // Unique only for contact-scoped documents; administrative/aggregate documents have no contactId.
        var uniqueOptions = new CreateIndexOptions<BsonDocument>
        {
            Name = "ux_catalog_events_contact_sequence",
            Unique = true,
            PartialFilterExpression = new BsonDocument("ContactId", new BsonDocument("$exists", true))
        };

        var claimKeys = new BsonDocument
        {
            ["Delivery.Status"] = 1,
            ["Delivery.NextAttemptAt"] = 1
        };

        await collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<BsonDocument>(uniqueKeys, uniqueOptions),
            new CreateIndexModel<BsonDocument>(claimKeys,
                new CreateIndexOptions<BsonDocument> { Name = "ix_catalog_events_delivery_status_next" })
        ]);
    }

    private static BsonDocument SerializePayload<T>(T payload)
    {
        if (payload is JsonElement element)
        {
            return element.ValueKind switch
            {
                JsonValueKind.Undefined or JsonValueKind.Null => new BsonDocument(),
                JsonValueKind.Object => BsonDocument.Parse(element.GetRawText()),
                _ => throw new ArgumentException("Event payload must be a JSON object.", nameof(payload))
            };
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
        var json = bson.ToJson(EventDocumentHashing.WriterSettings);

        if (typeof(T) == typeof(JsonElement))
            return (T)(object)JsonSerializer.Deserialize<JsonElement>(json);

        return JsonSerializer.Deserialize<T>(json, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true
        }) ?? throw new InvalidOperationException($"Failed to deserialize payload to {typeof(T).Name}");
    }
}

/// <summary>Canonical, deterministic hashing for stored event payloads.</summary>
public static class EventDocumentHashing
{
    internal static readonly JsonWriterSettings WriterSettings = new()
    {
        Indent = false,
        NewLineChars = string.Empty,
        OutputMode = JsonOutputMode.RelaxedExtendedJson
    };

    /// <summary>Computes the lowercase SHA-256 hash of the canonical payload JSON.</summary>
    public static string Compute(BsonDocument payload)
        => Compute(payload.ToJson(WriterSettings));

    /// <summary>Computes the lowercase SHA-256 hash of a payload JSON document.</summary>
    public static string Compute(JsonElement payload)
        => Compute(BsonDocument.Parse(payload.GetRawText()).ToJson(WriterSettings));

    /// <summary>Computes the lowercase SHA-256 hash of canonical payload JSON text.</summary>
    public static string Compute(string canonicalJson)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalJson)));
}
