using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Domain.Classification;
using LozefMessageCatalogService.Core.Domain.Common;
using LozefMessageCatalogService.Core.Domain.Contacts;
using LozefMessageCatalogService.Core.Domain.Departments;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL;

public sealed class DepartmentRepository(CatalogDbContext db, ICatalogSnapshotPort snapshots, ILogger<DepartmentRepository> logger) : IDepartmentRepository
{
    private readonly ILogger<DepartmentRepository> _logger = logger;

    public Task<Department?> GetByIdAsync(Guid id, CancellationToken ct)
        => db.Departments.FirstOrDefaultAsync(d => d.Id == id, ct);

    public Task<Department?> GetByCodeAsync(string code, CancellationToken ct)
        => db.Departments.FirstOrDefaultAsync(d => d.Code == code, ct);

    // The published snapshot is the operational catalog. The categories table is only a legacy
    // projection that is not refreshed on publication, so reading it directly hides every category
    // added through the versioned catalog. Fall back to the projection only when nothing is published.
    public async Task<Category?> GetCategoryAsync(string code, CancellationToken ct)
    {
        var snapshot = await snapshots.GetPublishedSnapshotAsync(ct);
        if (snapshot is not null)
            return snapshot.Categories
                .Where(c => string.Equals(c.Code, code, StringComparison.OrdinalIgnoreCase))
                .Select(TryMap)
                .FirstOrDefault(c => c is not null);
        return await db.Categories.FirstOrDefaultAsync(c => c.Code == code, ct);
    }

    public async Task<bool> CategoryEnabledAsync(string code, CancellationToken ct)
    {
        var snapshot = await snapshots.GetPublishedSnapshotAsync(ct);
        if (snapshot is not null)
            return snapshot.Categories.Any(c =>
                string.Equals(c.Code, code, StringComparison.OrdinalIgnoreCase) && c.Enabled);
        return await db.Categories.AnyAsync(c => c.Code == code && c.Enabled, ct);
    }

    public async Task<IReadOnlyList<Category>> GetEnabledCategoriesAsync(CancellationToken ct)
    {
        var snapshot = await snapshots.GetPublishedSnapshotAsync(ct);
        if (snapshot is not null)
        {
            var enabled = snapshot.Categories.Where(c => c.Enabled).ToList();
            _logger.LogDebug("GetEnabledCategoriesAsync: snapshot has {Count} enabled categories: {Codes}", 
                enabled.Count, string.Join(", ", enabled.Select(c => c.Code)));
            var mapped = MapMany(enabled).ToList();
            _logger.LogDebug("GetEnabledCategoriesAsync: after MapMany: {Count} categories: {Codes}",
                mapped.Count, string.Join(", ", mapped.Select(c => c.Code)));
            return mapped;
        }
        var fallback = await db.Categories.Where(c => c.Enabled).ToListAsync(ct);
        _logger.LogDebug("GetEnabledCategoriesAsync: fallback to db.Categories, got {Count}", fallback.Count);
        return fallback;
    }

    private Category? TryMap(CategorySnapshot category)
    {
        try
        {
            return Category.Create(category.Code, category.Name, category.Description,
                category.DepartmentId, category.Enabled);
        }
        catch (LozefMessageCatalogService.Core.Domain.Common.DomainException ex)
        {
            // A malformed entry must not break classification or review for the rest of the catalog.
            _logger.LogDebug("TryMap failed for category {Code}: {Error}", category.Code, ex.Message);
            return null;
        }
    }

    private IEnumerable<Category> MapMany(IEnumerable<CategorySnapshot> categories) =>
        categories.Select(TryMap).Where(c => c is not null).Cast<Category>();
}

public sealed class DispatchRepository(CatalogDbContext db) : IDispatchRepository
{
    public Task<Dispatch?> GetByContactAsync(Guid contactId, CancellationToken ct)
        => db.Dispatches.FirstOrDefaultAsync(d => d.ContactId == contactId, ct);

    public Task<Dispatch?> GetByIdAsync(Guid id, CancellationToken ct)
        => db.Dispatches.FirstOrDefaultAsync(d => d.Id == id, ct);

    public async Task AddAsync(Dispatch dispatch, CancellationToken ct)
    {
        db.Dispatches.Add(dispatch);
        await Task.CompletedTask;
    }

    public async Task<bool> TryUpdateAsync(Dispatch dispatch, ulong expectedVersion, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
    }
}

public sealed class DepartmentInbox(CatalogDbContext db) : IDepartmentInbox
{
    public Task<bool> ExistsForDispatchAsync(Guid dispatchId, CancellationToken ct)
        => db.DepartmentWorkItems.AnyAsync(w => w.DispatchId == dispatchId, ct);

    public async Task<DepartmentWorkItem> AddAsync(DepartmentWorkItem item, CancellationToken ct)
    {
        db.DepartmentWorkItems.Add(item);
        await Task.CompletedTask;
        return item;
    }

    public Task<DepartmentWorkItem?> GetByIdAsync(Guid id, CancellationToken ct)
        => db.DepartmentWorkItems.FirstOrDefaultAsync(w => w.Id == id, ct);

    public async Task<IReadOnlyList<DepartmentWorkItem>> ListAsync(
        Guid departmentId, int pageSize, DateTime? afterAvailableAt, Guid? afterId, CancellationToken ct)
    {
        var query = db.DepartmentWorkItems.Where(w => w.DepartmentId == departmentId);

        if (afterAvailableAt is not null && afterId is not null)
        {
            query = query.Where(w =>
                w.AvailableAt < afterAvailableAt ||
                (w.AvailableAt == afterAvailableAt && w.Id.CompareTo(afterId) < 0));
        }

        return await query
            .OrderByDescending(w => w.AvailableAt)
            .ThenByDescending(w => w.Id)
            .Take(pageSize)
            .ToListAsync(ct);
    }
}

public sealed class ProcessingOperationRepository(CatalogDbContext db) : IProcessingOperationRepository
{
    public Task<ProcessingOperation?> GetActiveAsync(Guid contactId, ProcessingStage stage, CancellationToken ct)
        => db.ProcessingOperations
            .Where(o => o.ContactId == contactId && o.Stage == stage &&
                        (o.Status == ProcessingStatus.Pending || o.Status == ProcessingStatus.Running))
            .OrderByDescending(o => o.Generation)
            .FirstOrDefaultAsync(ct);

    public Task<ProcessingOperation?> GetByGenerationAsync(Guid contactId, ProcessingStage stage, int generation, CancellationToken ct)
        => db.ProcessingOperations
            .FirstOrDefaultAsync(o => o.ContactId == contactId && o.Stage == stage && o.Generation == generation, ct);

    public async Task AddAsync(ProcessingOperation operation, CancellationToken ct)
    {
        db.ProcessingOperations.Add(operation);
        await Task.CompletedTask;
    }

    public async Task<bool> TryUpdateAsync(ProcessingOperation operation, ulong expectedVersion, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
    }

    public async Task<IReadOnlyList<ProcessingOperation>> GetPendingAsync(DateTime nowUtc, int max, CancellationToken ct)
        => await db.ProcessingOperations
            .Where(o => o.Status == ProcessingStatus.Pending && (o.NextAttemptAt == null || o.NextAttemptAt <= nowUtc))
            .OrderBy(o => o.NextAttemptAt)
            .Take(max)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<ProcessingOperation>> GetExpiredLeasesAsync(DateTime nowUtc, int max, CancellationToken ct)
        => await db.ProcessingOperations
            .Where(o => o.Status == ProcessingStatus.Running && o.LeaseUntil != null && o.LeaseUntil <= nowUtc)
            .OrderBy(o => o.LeaseUntil)
            .Take(max)
            .ToListAsync(ct);
}

public sealed class ReviewRepository(CatalogDbContext db) : IReviewRepository
{
    public Task<Review?> GetByOperationIdAsync(Guid operationId, CancellationToken ct)
        => db.Reviews.FirstOrDefaultAsync(r => r.OperationId == operationId, ct);

    public async Task AddAsync(Review review, CancellationToken ct)
    {
        db.Reviews.Add(review);
        await Task.CompletedTask;
    }
}

public sealed class RecoveryRepository(CatalogDbContext db) : IRecoveryRepository
{
    public Task<RecoveryRequest?> GetByOperationIdAsync(Guid operationId, CancellationToken ct)
        => db.RecoveryRequests.FirstOrDefaultAsync(r => r.OperationId == operationId, ct);

    public async Task AddAsync(RecoveryRequest recoveryRequest, CancellationToken ct)
    {
        db.RecoveryRequests.Add(recoveryRequest);
        await Task.CompletedTask;
    }
}