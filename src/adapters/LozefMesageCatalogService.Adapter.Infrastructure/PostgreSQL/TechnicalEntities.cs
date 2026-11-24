namespace LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL;

/// <summary>Technical staging row that moves an integration event into MongoDB.</summary>
public sealed class EventHandoffRow
{
    public Guid EventId { get; set; }
    public Guid ContactId { get; set; }
    public long Sequence { get; set; }
    public string EventType { get; set; } = string.Empty;
    public int SchemaVersion { get; set; } = 1;
    public DateTime OccurredAt { get; set; }
    public Guid CorrelationId { get; set; }
    public Guid? CausationId { get; set; }
    public string PayloadJson { get; set; } = "{}";
    public string PayloadHash { get; set; } = string.Empty;
    public string? DeliveryRoute { get; set; }
    public string Status { get; set; } = "pending";
    public int Attempts { get; set; }
    public DateTime? NextAttemptAt { get; set; }
    public DateTime? LeaseUntil { get; set; }
    public string? LeaseOwner { get; set; }
    public DateTime? TransferredAt { get; set; }
}

/// <summary>Receipt proving an event was enqueued to the transport at least once.</summary>
public sealed class TransportHandoffReceiptRow
{
    public Guid EventId { get; set; }
    public DateTime HandedOffAt { get; set; }
    public string PayloadHash { get; set; } = string.Empty;
}

public sealed class ConsumerReceiptRow
{
    public string ConsumerName { get; set; } = string.Empty;
    public Guid EventId { get; set; }
    public Guid ContactId { get; set; }
    public DateTime AppliedAt { get; set; }
    public string Result { get; set; } = string.Empty;
}

public sealed class PurgeRequestRow
{
    public Guid ContactId { get; set; }
    public DateTime RequestedAt { get; set; }
    public string Status { get; set; } = "pending";
}