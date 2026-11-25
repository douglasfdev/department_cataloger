using LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL;
using LozefMessageCatalogService.Core.Application.Common;
using LozefMessageCatalogService.Core.Application.Ports;
using Microsoft.EntityFrameworkCore;

namespace LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL.Repositories;

/// <summary>
/// Store for per-generation processing attempts.
/// </summary>
public sealed class ProcessingAttemptRepository : IProcessingAttemptStore
{
    private readonly CatalogDbContext _dbContext;

    public ProcessingAttemptRepository(CatalogDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<ProcessingAttemptRecord> CreateAsync(
        Guid operationId,
        int attemptNumber,
        long fencingToken,
        DateTime startedAtUtc,
        string? traceId = null,
        string? spanId = null,
        CancellationToken ct = default)
    {
        var attempt = new ProcessingAttempt
        {
            Id = Guid.NewGuid(),
            OperationId = operationId,
            AttemptNumber = attemptNumber,
            FencingToken = fencingToken,
            StartedAt = DateTime.SpecifyKind(startedAtUtc, DateTimeKind.Utc),
            Outcome = AttemptOutcome.Running,
            TraceId = traceId,
            SpanId = spanId
        };

        _dbContext.ProcessingAttempts.Add(attempt);
        await _dbContext.SaveChangesAsync(ct);
        return ToRecord(attempt);
    }

    public async Task CompleteAsync(
        Guid attemptId,
        AttemptOutcome outcome,
        DateTime endedAtUtc,
        string? errorCode = null,
        CancellationToken ct = default)
    {
        var attempt = await _dbContext.ProcessingAttempts
            .FirstOrDefaultAsync(x => x.Id == attemptId, ct);
        if (attempt is null) return;

        attempt.Outcome = outcome;
        attempt.EndedAt = DateTime.SpecifyKind(endedAtUtc, DateTimeKind.Utc);
        attempt.ErrorCode = errorCode;
        attempt.DurationSeconds = (int)(attempt.EndedAt.Value - attempt.StartedAt).TotalSeconds;

        _dbContext.ProcessingAttempts.Update(attempt);
        await _dbContext.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<ProcessingAttemptRecord>> GetByOperationAsync(
        Guid operationId,
        CancellationToken ct = default)
    {
        var rows = await _dbContext.ProcessingAttempts
            .Where(x => x.OperationId == operationId)
            .OrderBy(x => x.AttemptNumber)
            .AsNoTracking()
            .ToListAsync(ct);

        return rows.Select(ToRecord).ToList();
    }

    private static ProcessingAttemptRecord ToRecord(ProcessingAttempt x) => new(
        x.Id, x.OperationId, x.AttemptNumber, x.FencingToken, x.StartedAt, x.EndedAt,
        x.Outcome, x.ErrorCode, x.DurationSeconds, x.TraceId, x.SpanId);
}