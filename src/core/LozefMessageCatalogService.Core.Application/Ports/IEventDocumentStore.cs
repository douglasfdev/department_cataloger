using System.Text.Json;

namespace LozefMessageCatalogService.Core.Application.Ports;

/// <summary>
/// Generic document store for event documents.
/// Accepts DTOs and JsonElement; never resolves CLR types from messages.
/// Uses _id = eventId (UUID) with idempotent insert and hash comparison.
/// </summary>
public interface IEventDocumentStore
{
    /// <summary>
    /// Stores an event document with idempotent insert and hash comparison.
    /// </summary>
    /// <typeparam name="T">Payload type (DTO or JsonElement).</typeparam>
    /// <param name="eventId">Stable UUID identifier (used as Mongo _id).</param>
    /// <param name="metadata">Document metadata (eventType, schemaVersion, correlationId, causationId, storeAlias).</param>
    /// <param name="payload">Document payload (DTO or JsonElement).</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Outcome indicating inserted, already present, or hash conflict.</returns>
    Task<DocumentStoreOutcome> StoreAsync<T>(
        Guid eventId,
        EventDocumentMetadata metadata,
        T payload,
        CancellationToken ct = default);

    /// <summary>
    /// Retrieves an event document by store alias and event ID.
    /// </summary>
    /// <typeparam name="T">Expected payload type (DTO or JsonElement).</typeparam>
    /// <param name="storeAlias">Configured store alias (resolves to collection).</param>
    /// <param name="eventId">Stable UUID identifier.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Document if found, null otherwise.</returns>
    Task<EventDocument<T>?> GetAsync<T>(
        string storeAlias,
        Guid eventId,
        CancellationToken ct = default);
}

/// <summary>
/// Metadata for an event document (no payload).</summary>
public sealed record EventDocumentMetadata(
    string EventType,
    int SchemaVersion,
    Guid CorrelationId,
    Guid? CausationId,
    string StoreAlias,
    Guid? ContactId = null,
    int Sequence = 1,
    DateTime? OccurredAt = null);

/// <summary>
/// Stored event document with payload.</summary>
public sealed record EventDocument<T>(
    Guid EventId,
    EventDocumentMetadata Metadata,
    T Payload,
    string ContentHash,
    DateTime StoredAt,
    int Sequence);

/// <summary>
/// Outcome of an idempotent document store operation.</summary>
public enum DocumentStoreOutcome
{
    /// <summary>Document was inserted.</summary>
    Inserted,

    /// <summary>Document already existed with matching hash.</summary>
    AlreadyPresent,

    /// <summary>Document already existed but hash differs (type/schema mismatch).</summary>
    HashConflict
}