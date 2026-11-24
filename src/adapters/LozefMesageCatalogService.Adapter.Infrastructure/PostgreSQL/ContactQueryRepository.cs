using LozefMesageCatalogService.Adapter.Infrastructure.Security;
using LozefMessageCatalogService.Core.Application.Errors;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Domain.Contacts;
using Microsoft.EntityFrameworkCore;

namespace LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL;

public sealed class ContactQueryRepository(CatalogDbContext db, CursorCodec cursorCodec) : IContactQueryRepository
{
    public async Task<ContactPage> ListAsync(CatalogFilter filter, int pageSize, string? cursor, CancellationToken ct)
    {
        var query = db.Contacts.AsNoTracking().AsQueryable();

        if (filter.DepartmentId is not null)
            query = query.Where(c => c.DepartmentId == filter.DepartmentId);
        if (filter.DepartmentScope is { Count: > 0 })
        {
            var ids = filter.DepartmentScope.Select(Guid.Parse).ToList();
            query = query.Where(c => c.DepartmentId != null && ids.Contains(c.DepartmentId.Value));
        }
        if (!string.IsNullOrWhiteSpace(filter.Category))
            query = query.Where(c => c.CategoryCode == filter.Category);
        if (filter.Priority is not null)
            query = query.Where(c => c.Priority == filter.Priority);
        if (filter.Status is not null)
            query = query.Where(c => c.Status == filter.Status);
        if (filter.ReceivedFrom is not null)
            query = query.Where(c => c.ReceivedAt >= filter.ReceivedFrom);
        if (filter.ReceivedTo is not null)
            query = query.Where(c => c.ReceivedAt < filter.ReceivedTo);

        CursorPayload? decoded;
        try { decoded = cursorCodec.TryDecode(cursor); }
        catch { throw new ValidationException("invalid_cursor", "Cursor is invalid."); }

        if (decoded is not null)
        {
            query = query.Where(c =>
                c.ReceivedAt < decoded.ReceivedAt ||
                (c.ReceivedAt == decoded.ReceivedAt && c.Id.CompareTo(decoded.Id) < 0));
        }

        var rows = await query
            .OrderByDescending(c => c.ReceivedAt)
            .ThenByDescending(c => c.Id)
            .Take(pageSize + 1)
            .ToListAsync(ct);

        bool hasMore = rows.Count > pageSize;
        if (hasMore) rows.RemoveAt(rows.Count - 1);

        var items = rows.Select(c => new ContactListItem(
            c.Id, c.DepartmentId, c.CategoryCode, c.Priority, c.Subject, c.Status, c.ReceivedAt)).ToList();

        string? next = hasMore && rows.Count > 0
            ? cursorCodec.Encode(new CursorPayload(rows[^1].ReceivedAt, rows[^1].Id))
            : null;

        return new ContactPage(items, next);
    }
}

public sealed class ContactDetailsRepository(CatalogDbContext db) : IContactDetailsRepository
{
    public async Task<ContactDetails?> GetAsync(Guid id, CancellationToken ct)
    {
        var c = await db.Contacts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return null;

        ClassificationView? classification = c.CategoryCode is null
            ? null
            : new ClassificationView(
                c.CategoryCode,
                c.Priority ?? Priority.Normal,
                c.Subject ?? string.Empty,
                c.ReceivedAt,
                c.ClassifiedAt,
                c.ClassificationSource);

        string? failure = c.Status == ContactStatus.Failed ? "processing_failed" : null;

        return new ContactDetails(
            c.Id, c.CustomerId, c.Content, c.ReceivedAt, c.Status, c.Version,
            classification, c.DepartmentId, failure);
    }
}