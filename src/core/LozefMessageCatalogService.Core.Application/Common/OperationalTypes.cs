namespace LozefMessageCatalogService.Core.Application.Common;

/// <summary>Stage of the pipeline that produced an operational occurrence.</summary>
public enum OperationalStage
{
    Receive,
    Classify,
    Dispatch,
    Handoff,
    Outbox
}

/// <summary>Kind of operational occurrence (what happened at a stage).</summary>
public enum OperationalKind
{
    ReceiveStarted,
    ReceiveCompleted,
    WaitStarted,
    ClassifyStarted,
    AiCompleted,
    ApplyCompleted,
    DispatchStarted,
    DeliveryConfirmed,
    RetryScheduled,
    ReviewRequired,
    Interrupted,
    Failed
}

/// <summary>Outcome of a processing attempt.</summary>
public enum AttemptOutcome
{
    Running,
    Succeeded,
    Failed,
    Interrupted
}

/// <summary>Immutable snapshot of an operational occurrence exchanged across layers.</summary>
public sealed record OperationalOccurrenceRecord(
    Guid Id,
    Guid ContactId,
    long Sequence,
    OperationalStage Stage,
    OperationalKind Kind,
    DateTime OccurredAt,
    Guid? OperationId,
    Guid? AttemptId,
    int? DurationSeconds,
    string? SafeReasonCode,
    string? TraceId,
    string? SpanId);

/// <summary>Immutable snapshot of a processing attempt exchanged across layers.</summary>
public sealed record ProcessingAttemptRecord(
    Guid Id,
    Guid OperationId,
    int AttemptNumber,
    long FencingToken,
    DateTime StartedAt,
    DateTime? EndedAt,
    AttemptOutcome Outcome,
    string? ErrorCode,
    int? DurationSeconds,
    string? TraceId,
    string? SpanId);