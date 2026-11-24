using LozefMessageCatalogService.Core.Domain.Common;

namespace LozefMessageCatalogService.Core.Domain.Events;

/// <summary>
/// Immutable integration event envelope. The payload is a minimal, JSON-serializable object;
/// it must never contain the full message text or secrets.
/// </summary>
public sealed record CatalogEvent
{
    public required Guid EventId { get; init; }
    public required Guid ContactId { get; init; }
    public required ulong Sequence { get; init; }
    public required string EventType { get; init; }
    public required int SchemaVersion { get; init; }
    public required DateTime OccurredAt { get; init; }
    public required Guid CorrelationId { get; init; }
    public Guid? CausationId { get; init; }
    public required object Payload { get; init; }

    public const int CurrentSchemaVersion = 1;
}

public static class CatalogEventTypes
{
    public const string ContactReceived = "ContactReceived";
    public const string ClassificationOccurred = "ClassificationOccurred";
    public const string DispatchRequested = "DispatchRequested";
    public const string DispatchConfirmed = "DispatchConfirmed";
    public const string ProcessingFailed = "ProcessingFailed";
    public const string ManualReviewRequested = "ManualReviewRequested";
    public const string ManualReviewCompleted = "ManualReviewCompleted";
}

/// <summary>Builder ensuring mandatory identity, version, correlation and timestamp fields.</summary>
public sealed class CatalogEventBuilder
{
    private Guid _eventId = Guid.NewGuid();
    private Guid _contactId;
    private ulong _sequence;
    private string _eventType = string.Empty;
    private DateTime _occurredAt = DateTime.UtcNow;
    private Guid _correlationId;
    private Guid? _causationId;
    private object _payload = new { };

    public CatalogEventBuilder WithEventId(Guid eventId) { _eventId = eventId; return this; }
    public CatalogEventBuilder ForContact(Guid contactId) { _contactId = contactId; return this; }
    public CatalogEventBuilder WithSequence(ulong sequence) { _sequence = sequence; return this; }
    public CatalogEventBuilder OfType(string eventType) { _eventType = eventType; return this; }
    public CatalogEventBuilder OccurredAt(DateTime occurredAtUtc)
    {
        _occurredAt = DateTime.SpecifyKind(occurredAtUtc, DateTimeKind.Utc);
        return this;
    }
    public CatalogEventBuilder WithCorrelation(Guid correlationId) { _correlationId = correlationId; return this; }
    public CatalogEventBuilder WithCausation(Guid? causationId) { _causationId = causationId; return this; }
    public CatalogEventBuilder WithPayload(object payload) { _payload = payload; return this; }

    public CatalogEvent Build()
    {
        if (_contactId == Guid.Empty) throw new DomainException("event_contact_required", "ContactId is required.");
        if (_sequence < 1) throw new DomainException("event_sequence_invalid", "Sequence must be >= 1.");
        if (string.IsNullOrWhiteSpace(_eventType)) throw new DomainException("event_type_required", "EventType is required.");
        if (_correlationId == Guid.Empty) throw new DomainException("event_correlation_required", "CorrelationId is required.");

        return new CatalogEvent
        {
            EventId = _eventId,
            ContactId = _contactId,
            Sequence = _sequence,
            EventType = _eventType,
            SchemaVersion = CatalogEvent.CurrentSchemaVersion,
            OccurredAt = _occurredAt,
            CorrelationId = _correlationId,
            CausationId = _causationId,
            Payload = _payload
        };
    }
}