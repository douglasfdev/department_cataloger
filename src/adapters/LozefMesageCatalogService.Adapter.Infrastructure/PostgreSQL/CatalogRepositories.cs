using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Domain.Classification;
using LozefMessageCatalogService.Core.Domain.Contacts;
using LozefMessageCatalogService.Core.Domain.Departments;
using Microsoft.EntityFrameworkCore;

namespace LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL;

public sealed class DepartmentRepository(CatalogDbContext db) : IDepartmentRepository
{
    public Task<Department?> GetByIdAsync(Guid id, CancellationToken ct)
        => db.Departments.FirstOrDefaultAsync(d => d.Id == id, ct);

    public Task<Department?> GetByCodeAsync(string code, CancellationToken ct)
        => db.Departments.FirstOrDefaultAsync(d => d.Code == code, ct);

    public Task<Category?> GetCategoryAsync(string code, CancellationToken ct)
        => db.Categories.FirstOrDefaultAsync(c => c.Code == code, ct);

    public Task<bool> CategoryEnabledAsync(string code, CancellationToken ct)
        => db.Categories.AnyAsync(c => c.Code == code && c.Enabled, ct);

    public async Task<IReadOnlyList<Category>> GetEnabledCategoriesAsync(CancellationToken ct)
        => await db.Categories.Where(c => c.Enabled).ToListAsync(ct);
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