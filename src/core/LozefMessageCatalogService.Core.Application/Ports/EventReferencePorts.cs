using System.Text.Json;

namespace LozefMessageCatalogService.Core.Application.Ports;

/// <summary>
/// Reference to an event document stored in the document store.
/// Contains only identity and routing information — NEVER payload.
/// Used for messaging-by-reference: broker carries only this reference,
/// consumer retrieves full document from document store by eventId.
/// </summary>
public sealed record EventDocumentReference(
    /// <summary>Stable UUID identifier (matches Mongo _id).</summary>
    Guid EventId,

    /// <summary>Business event type (e.g., "ContactReceived", "ContactClassified").</summary>
    string EventType,

    /// <summary>Schema version of the event document.</summary>
    int SchemaVersion,

    /// <summary>Configured store alias (resolves to collection at runtime, never sent by client).</summary>
    string StoreAlias,

    /// <summary>Correlation ID for tracing.</summary>
    Guid CorrelationId,

    /// <summary>Causation ID for event chaining.</summary>
    Guid? CausationId,

    /// <summary>SHA-256 hash of the original payload for integrity verification.</summary>
    string PayloadHash,

    /// <summary>Logical route name (resolved to exchange/queue via topology config).</summary>
    string Route);

/// <summary>
/// Publisher for event document references.
/// Implemented by messaging adapter (Wolverine-based), depending only on logical routes.
/// Never exposes RabbitMQ, exchange, queue, or transport details to the core.
/// </summary>
public interface IEventReferencePublisher
{
    /// <summary>
    /// Publishes an event document reference to the configured logical route.
    /// The reference is enqueued in the Wolverine outbox (PostgreSQL spool) atomically
    /// with the business transaction when used within a Wolverine EF Core transaction.
    /// </summary>
    /// <param name="reference">Event document reference to publish.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Task representing the publish operation.</returns>
    Task PublishAsync(EventDocumentReference reference, CancellationToken ct = default);
}

/// <summary>
/// Handler for event document references.
/// Validates reference, retrieves document from store, dispatches to allowed handler.
/// </summary>
public interface IEventDocumentReferenceHandler
{
    /// <summary>
    /// Handles an event document reference by validating, retrieving, and dispatching.
    /// </summary>
    /// <param name="reference">The event document reference.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Task representing the handling operation.</returns>
    Task HandleAsync(EventDocumentReference reference, CancellationToken ct = default);
}