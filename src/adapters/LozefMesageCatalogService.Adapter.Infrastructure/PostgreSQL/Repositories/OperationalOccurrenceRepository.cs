using LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL;
using LozefMessageCatalogService.Core.Application.Common;
using LozefMessageCatalogService.Core.Application.Ports;
using Microsoft.EntityFrameworkCore;

namespace LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL.Repositories;

/// <summary>
/// Append-only store for the operational timeline (PostgreSQL is the authority).
/// </summary>
public sealed class OperationalOccurrenceRepository : IOperationalOccurrenceStore
{
    private readonly CatalogDbContext _dbContext;

    public OperationalOccurrenceRepository(CatalogDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<OperationalOccurrenceRecord> AppendAsync(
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
        CancellationToken ct = default)
    {
        var sequence = await GetSequenceAsync(contactId, ct) + 1;

        var occurrence = new OperationalOccurrence
        {
            Id = Guid.NewGuid(),
            ContactId = contactId,
            Sequence = sequence,
            Stage = stage,
            Kind = kind,
            OccurredAt = DateTime.SpecifyKind(occurredAtUtc, DateTimeKind.Utc),
            OperationId = operationId,
            AttemptId = attemptId,
            DurationSeconds = durationSeconds,
            SafeReasonCode = safeReasonCode,
            TraceId = traceId,
            SpanId = spanId
        };

        _dbContext.OperationalOccurrences.Add(occurrence);
        await _dbContext.SaveChangesAsync(ct);
        return ToRecord(occurrence);
    }

    public async Task<IReadOnlyList<OperationalOccurrenceRecord>> GetByContactAsync(
        Guid contactId,
        long afterSequence = 0,
        int pageSize = 100,
        CancellationToken ct = default)
    {
        var rows = await _dbContext.OperationalOccurrences
            .Where(x => x.ContactId == contactId && x.Sequence > afterSequence)
            .OrderBy(x => x.Sequence)
            .Take(pageSize)
            .AsNoTracking()
            .ToListAsync(ct);

        return rows.Select(ToRecord).ToList();
    }

    public async Task<long> GetSequenceAsync(Guid contactId, CancellationToken ct = default)
    {
        return await _dbContext.OperationalOccurrences
            .Where(x => x.ContactId == contactId)
            .MaxAsync(x => (long?)x.Sequence, ct) ?? 0;
    }

    private static OperationalOccurrenceRecord ToRecord(OperationalOccurrence x) => new(
        x.Id, x.ContactId, x.Sequence, x.Stage, x.Kind, x.OccurredAt,
        x.OperationId, x.AttemptId, x.DurationSeconds, x.SafeReasonCode, x.TraceId, x.SpanId);
}