using System.Text.Json;
using LozefMessageCatalogService.Core.Domain.Contacts;

namespace LozefMessageCatalogService.Core.Application.Ports;

/// <summary>Result of an AI classification attempt (supports both v1 and v2 tool schemas).</summary>
public sealed record ClassificationResult(
    bool NeedsReview,
    string? CategoryCode,
    Priority? Priority,
    string? Subject,
    string? ReviewReason,
    string? ReasonCode = null,
    double? Confidence = null,
    Guid? ProblemId = null,
    string? CatalogVersion = null,
    ClassificationEvidence? Evidence = null)
{
    public static ClassificationResult Review(string reason) =>
        new(true, null, null, null, reason, ReasonCode: reason);

    public static ClassificationResult Review(string reason, string reasonCode, double? confidence = null) =>
        new(true, null, null, null, reason, ReasonCode: reasonCode, Confidence: confidence);
}

/// <summary>Bounded structured audit evidence; never raw provider output or search queries.</summary>
public sealed record ClassificationEvidence(Guid RevisionId, int SearchCalls, int TotalMatches,
    bool Truncated, string RetrievedProblemIds, string? PriorityQuote);

public interface IMessageClassifier
{
    Task<ClassificationResult> ClassifyAsync(Contact contact, IReadOnlyCollection<string> availableCategories, CancellationToken ct);
}

/// <summary>Outbound event envelope independent from transport/infrastructure.</summary>
public sealed record OutboundEvent(
    Guid EventId,
    Guid ContactId,
    ulong Sequence,
    string EventType,
    int SchemaVersion,
    DateTime OccurredAt,
    Guid CorrelationId,
    Guid? CausationId,
    JsonElement Payload,
    string PayloadHash);

public interface IEventHandoffStore
{
    Task<Guid?> CreatePendingAsync(OutboundEvent evt, CancellationToken ct);
    Task<IReadOnlyList<HandoffRecord>> ClaimBatchAsync(int batchSize, string leaseOwner, TimeSpan lease, CancellationToken ct);
    Task MarkTransferredAsync(Guid eventId, string leaseOwner, CancellationToken ct);
    Task RescheduleAsync(Guid eventId, string leaseOwner, DateTime nextAttemptAtUtc, int attempts, CancellationToken ct);
    Task SuspendAsync(Guid eventId, string leaseOwner, string reason, CancellationToken ct);
    Task<int> PurgeTransferredBeforeAsync(DateTime beforeUtc, CancellationToken ct);
}

public sealed record HandoffRecord(
    Guid EventId,
    Guid ContactId,
    ulong Sequence,
    string EventType,
    int SchemaVersion,
    DateTime OccurredAt,
    Guid CorrelationId,
    Guid? CausationId,
    JsonElement Payload,
    string PayloadHash,
    int Attempts);

public interface IMongoEventOutbox
{
    /// <summary>Idempotent insert by eventId; verifies payload hash on repeat.</summary>
    Task<MongoWriteOutcome> UpsertInsertOnlyAsync(OutboundEvent evt, CancellationToken ct);
    Task<IReadOnlyList<MongoOutboxRecord>> ClaimBatchAsync(int batchSize, string leaseOwner, TimeSpan lease, DateTime nowUtc, CancellationToken ct);
    Task MarkHandedOffAsync(Guid eventId, string leaseOwner, CancellationToken ct);
    Task RescheduleAsync(Guid eventId, string leaseOwner, DateTime nextAttemptUtc, int attempts, CancellationToken ct);
    Task SuspendAsync(Guid eventId, string leaseOwner, string reason, CancellationToken ct);
    Task<int> PurgeBeforeAsync(DateTime beforeUtc, CancellationToken ct);
}

public enum MongoWriteOutcome
{
    Inserted,
    AlreadyPresent,
    HashConflict
}

public sealed record MongoOutboxRecord(
    Guid EventId,
    Guid ContactId,
    ulong Sequence,
    string EventType,
    int SchemaVersion,
    DateTime OccurredAt,
    Guid CorrelationId,
    Guid? CausationId,
    JsonElement Payload,
    string PayloadHash,
    int Attempts);

/// <summary>Durable transport spool commit; the enqueue itself is performed by the transport adapter.</summary>
public interface ITransportOutbox
{
    Task<bool> ReceiptExistsAsync(Guid eventId, CancellationToken ct);
    Task RecordReceiptAsync(Guid eventId, string payloadHash, CancellationToken ct);
}

/// <summary>Consumer-side receipt tracking for exactly-once processing guarantees.</summary>
public interface IConsumerReceiptRepository
{
    Task RecordAsync(string consumerName, Guid eventId, Guid contactId, CancellationToken ct);
}

/// <summary>Sanitized history projection.</summary>
public sealed record HistoryEntry(
    Guid EventId,
    string Type,
    ulong Sequence,
    DateTime OccurredAt,
    JsonElement Details);

public sealed record HistoryPage(
    IReadOnlyList<HistoryEntry> Items,
    ulong? NextSequenceCursor,
    bool HistoryPending);

public interface IEventHistory
{
    Task<HistoryPage> GetAsync(Guid contactId, int pageSize, ulong? afterSequence, CancellationToken ct);
}

/// <summary>Transport-agnostic publisher for integration events (implemented by a messaging adapter).</summary>
public interface IIntegrationEventBus
{
    Task PublishAsync(OutboundEvent evt, CancellationToken ct);
}