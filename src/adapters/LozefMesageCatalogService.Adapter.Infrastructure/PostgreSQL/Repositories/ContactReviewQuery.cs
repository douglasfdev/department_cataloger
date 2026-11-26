using System.Data;
using System.Text.Json;
using LozefMessageCatalogService.Core.Application.Ports;
using Microsoft.EntityFrameworkCore;

namespace LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL.Repositories;

public sealed class ContactReviewQuery(CatalogDbContext db, ICatalogSnapshotPort snapshots) : IContactReviewQuery
{
    public async Task<ContactReviewDetails?> GetAsync(Guid id, CancellationToken ct)
    {
        // Contact version, immutable AI result and human audit must describe the same snapshot.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var contact = await db.Contacts.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct);
        if (contact is null) return null;
        var decisions = await db.Reviews.AsNoTracking().Where(r => r.ContactId == id)
            .OrderByDescending(r => r.CreatedAt).Select(r => new ReviewDecision(
                r.NewCategoryCode, r.NewPriority, r.NewSubject, r.Justification, r.CreatedAt)).ToListAsync(ct);
        var analysis = contact.AiAnalysisJson is null ? null
            : JsonSerializer.Deserialize<ClassificationResult>(contact.AiAnalysisJson);
        await transaction.CommitAsync(ct);
        return new(contact.Id, contact.Content, contact.Status, contact.Version, analysis,
            contact.CategoryCode, contact.Priority, contact.Subject, contact.ClassificationSource, decisions);
    }

    public async Task<IReadOnlyList<ReviewCategory>> GetCategoriesAsync(CancellationToken ct)
    {
        // Review must offer exactly the categories of the published snapshot; the legacy categories
        // projection can lag behind a publication and would hide valid catalog entries.
        var snapshot = await snapshots.GetPublishedSnapshotAsync(ct);
        if (snapshot is not null)
            return snapshot.Categories
                .Where(c => c.Enabled && snapshot.Departments.Any(d => d.Id == c.DepartmentId && d.Active))
                .OrderBy(c => c.Code, StringComparer.Ordinal)
                .Select(c => new ReviewCategory(c.Code, c.DepartmentId))
                .ToList();

        return await (from category in db.Categories.AsNoTracking()
                      join department in db.Departments.AsNoTracking() on category.DepartmentId equals department.Id
                      where category.Enabled && department.Active
                      orderby category.Code
                      select new ReviewCategory(category.Code, department.Id)).ToListAsync(ct);
    }
}
