using LozefMessageCatalogService.Core.Application.Common;
using LozefMessageCatalogService.Core.Domain.Contacts;

namespace LozefMessageCatalogService.Core.Application.Ports;

/// <summary>
/// Append-only store for the operational timeline (PostgreSQL is the authority).
/// </summary>
public interface IOperationalOccurrenceStore
{
    Task<OperationalOccurrenceRecord> AppendAsync(
        Guid contactId,
        OperationalStage stage,
        OperationalKind kind,
        DateTime occurredAtUtc,
        Guid? operationId = null,
        Guid? attemptId = null,
        int? durationSeconds = null,
        string? safeReasonCode = null,
        string? traceId = null,
        string? spanId = null,
        CancellationToken ct = default);

    Task<IReadOnlyList<OperationalOccurrenceRecord>> GetByContactAsync(
        Guid contactId,
        long afterSequence = 0,
        int pageSize = 100,
        CancellationToken ct = default);

    Task<long> GetSequenceAsync(Guid contactId, CancellationToken ct = default);
}

/// <summary>
/// Store for per-generation processing attempts.
/// </summary>
public interface IProcessingAttemptStore
{
    Task<ProcessingAttemptRecord> CreateAsync(
        Guid operationId,
        int attemptNumber,
        long fencingToken,
        DateTime startedAtUtc,
        string? traceId = null,
        string? spanId = null,
        CancellationToken ct = default);

    Task CompleteAsync(
        Guid attemptId,
        AttemptOutcome outcome,
        DateTime endedAtUtc,
        string? errorCode = null,
        CancellationToken ct = default);

    Task<IReadOnlyList<ProcessingAttemptRecord>> GetByOperationAsync(
        Guid operationId,
        CancellationToken ct = default);
}

/// <summary>Consistent read model for the contact observation endpoint.</summary>
public sealed record ContactOperationSnapshot(
    Guid ContactId,
    ContactStatus BusinessStatus,
    long Revision,
    string? CategoryCode,
    string? Priority,
    string? Subject,
    string? DepartmentCode,
    Guid? DepartmentId,
    string? DispatchStatus,
    string? FailureCode,
    string? SafeReasonCode,
    IReadOnlyList<OperationalOccurrenceRecord> Occurrences);

public interface IContactObservationQuery
{
    Task<ContactOperationSnapshot?> GetAsync(
        Guid contactId,
        long afterSequence,
        int pageSize,
        CancellationToken ct);
}

/// <summary>Aggregate indicators computed from committed operational records.</summary>
public sealed record OperationalIndicators(
    DateTime From,
    DateTime To,
    long Received,
    long Classified,
    long FailedAttempts,
    long RetryAttempts,
    double AverageStageDurationSeconds);

public interface IOperationalIndicatorsQuery
{
    Task<OperationalIndicators> GetAsync(DateTime from, DateTime to, CancellationToken ct);
}