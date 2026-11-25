using LozefMessageCatalogService.Core.Application.Common;

namespace LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL;

/// <summary>
/// Operational occurrence — monotonic sequence per contact, single source of truth for timeline.
/// </summary>
public sealed class OperationalOccurrence
{
    public Guid Id { get; set; }
    public Guid ContactId { get; set; }
    public long Sequence { get; set; }
    public OperationalStage Stage { get; set; }
    public OperationalKind Kind { get; set; }
    public DateTime OccurredAt { get; set; }
    public Guid? OperationId { get; set; }
    public Guid? AttemptId { get; set; }
    public int? DurationSeconds { get; set; }
    public string? SafeReasonCode { get; set; }
    public string? TraceId { get; set; }
    public string? SpanId { get; set; }
}

/// <summary>
/// Processing attempt — tracks each attempt within an operation generation.
/// </summary>
public sealed class ProcessingAttempt
{
    public Guid Id { get; set; }
    public Guid OperationId { get; set; }
    public int AttemptNumber { get; set; }
    public long FencingToken { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public AttemptOutcome Outcome { get; set; }
    public string? ErrorCode { get; set; }
    public int? DurationSeconds { get; set; }
    public string? TraceId { get; set; }
    public string? SpanId { get; set; }
}