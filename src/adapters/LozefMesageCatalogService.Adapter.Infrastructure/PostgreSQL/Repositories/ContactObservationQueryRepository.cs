using LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL;
using LozefMessageCatalogService.Core.Application.Common;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Domain.Contacts;
using Microsoft.EntityFrameworkCore;

namespace LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL.Repositories;

/// <summary>
/// Consistent read model for the contact observation endpoint. PostgreSQL is the authority;
/// telemetry (Jaeger) is only corroborating evidence fetched separately.
/// </summary>
public sealed class ContactObservationQueryRepository : IContactObservationQuery
{
    private readonly CatalogDbContext _dbContext;

    public ContactObservationQueryRepository(CatalogDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<ContactOperationSnapshot?> GetAsync(
        Guid contactId,
        long afterSequence,
        int pageSize,
        CancellationToken ct)
    {
        var contact = await _dbContext.Contacts
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == contactId, ct);
        if (contact is null) return null;

        var dispatch = await _dbContext.Dispatches
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.ContactId == contactId, ct);

        string? departmentCode = null;
        if (contact.DepartmentId is not null)
        {
            departmentCode = await _dbContext.Departments
                .AsNoTracking()
                .Where(x => x.Id == contact.DepartmentId)
                .Select(x => x.Code)
                .FirstOrDefaultAsync(ct);
        }

        var occurrences = await _dbContext.OperationalOccurrences
            .AsNoTracking()
            .Where(x => x.ContactId == contactId && x.Sequence > afterSequence)
            .OrderBy(x => x.Sequence)
            .Take(pageSize)
            .ToListAsync(ct);

        var revision = occurrences.Count > 0 ? occurrences[^1].Sequence : 0;

        var failure = await _dbContext.ProcessingOperations
            .AsNoTracking()
            .Where(x => x.ContactId == contactId && x.Status == ProcessingStatus.Failed)
            .OrderByDescending(x => x.Generation)
            .Select(x => new { x.LastErrorCode, x.SanitizedReason })
            .FirstOrDefaultAsync(ct);

        return new ContactOperationSnapshot(
            ContactId: contact.Id,
            BusinessStatus: contact.Status,
            Revision: revision,
            CategoryCode: contact.CategoryCode,
            Priority: contact.Priority?.ToString(),
            Subject: contact.Subject,
            DepartmentCode: departmentCode,
            DepartmentId: contact.DepartmentId,
            DispatchStatus: dispatch?.Status.ToString(),
            FailureCode: failure?.LastErrorCode,
            SafeReasonCode: failure?.SanitizedReason,
            Occurrences: occurrences.Select(ToRecord).ToList());
    }

    private static OperationalOccurrenceRecord ToRecord(OperationalOccurrence x) => new(
        x.Id, x.ContactId, x.Sequence, x.Stage, x.Kind, x.OccurredAt,
        x.OperationId, x.AttemptId, x.DurationSeconds, x.SafeReasonCode, x.TraceId, x.SpanId);
}