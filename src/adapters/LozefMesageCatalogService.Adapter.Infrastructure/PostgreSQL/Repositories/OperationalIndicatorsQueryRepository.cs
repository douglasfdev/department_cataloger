using LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL;
using LozefMessageCatalogService.Core.Application.Common;
using LozefMessageCatalogService.Core.Application.Ports;
using Microsoft.EntityFrameworkCore;

namespace LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL.Repositories;

/// <summary>
/// Aggregate operational indicators computed from committed operational records.
/// No individual dimensions (protocols) are ever returned here.
/// </summary>
public sealed class OperationalIndicatorsQueryRepository : IOperationalIndicatorsQuery
{
    private readonly CatalogDbContext _dbContext;

    public OperationalIndicatorsQueryRepository(CatalogDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<OperationalIndicators> GetAsync(DateTime from, DateTime to, CancellationToken ct)
    {
        var received = await _dbContext.OperationalOccurrences
            .AsNoTracking()
            .CountAsync(x => x.Stage == OperationalStage.Receive
                             && x.Kind == OperationalKind.ReceiveCompleted
                             && x.OccurredAt >= from && x.OccurredAt < to, ct);

        var classified = await _dbContext.OperationalOccurrences
            .AsNoTracking()
            .CountAsync(x => x.Stage == OperationalStage.Classify
                             && x.Kind == OperationalKind.ApplyCompleted
                             && x.OccurredAt >= from && x.OccurredAt < to, ct);

        var failedAttempts = await _dbContext.ProcessingAttempts
            .AsNoTracking()
            .CountAsync(x => (x.Outcome == AttemptOutcome.Failed || x.Outcome == AttemptOutcome.Interrupted)
                             && x.StartedAt >= from && x.StartedAt < to, ct);

        var retryAttempts = await _dbContext.ProcessingAttempts
            .AsNoTracking()
            .CountAsync(x => x.AttemptNumber > 1 && x.StartedAt >= from && x.StartedAt < to, ct);

        var durations = await _dbContext.ProcessingAttempts
            .AsNoTracking()
            .Where(x => x.EndedAt != null && x.DurationSeconds != null
                        && x.StartedAt >= from && x.StartedAt < to)
            .Select(x => (double)x.DurationSeconds!.Value)
            .ToListAsync(ct);

        var average = durations.Count == 0 ? 0d : durations.Average();

        return new OperationalIndicators(from, to, received, classified, failedAttempts, retryAttempts, average);
    }
}