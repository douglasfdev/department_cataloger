using LozefMessageCatalogService.Core.Domain.Classification;
using LozefMessageCatalogService.Core.Domain.Contacts;
using LozefMessageCatalogService.Core.Domain.Departments;

namespace LozefMessageCatalogService.Core.Application.Ports;

/// <summary>Result of persisting a contact creation attempt.</summary>
public sealed record CreateContactResult(Contact Contact, bool Created);

public interface IContactRepository
{
    Task<Contact?> FindByIdentityAsync(string customerId, string channel, string sourceMessageId, CancellationToken ct);
    Task<Contact?> GetByIdAsync(Guid id, CancellationToken ct);
    Task<CreateContactResult> CreateAsync(Contact contact, CancellationToken ct);
    Task<bool> TryUpdateAsync(Contact contact, ulong expectedVersion, CancellationToken ct);
    Task<ulong> NextSequenceAsync(Guid contactId, CancellationToken ct);
}

public interface IDepartmentRepository
{
    Task<Department?> GetByIdAsync(Guid id, CancellationToken ct);
    Task<Department?> GetByCodeAsync(string code, CancellationToken ct);
    Task<Category?> GetCategoryAsync(string code, CancellationToken ct);
    Task<bool> CategoryEnabledAsync(string code, CancellationToken ct);
    Task<IReadOnlyList<Category>> GetEnabledCategoriesAsync(CancellationToken ct);
}

public interface IDispatchRepository
{
    Task<Dispatch?> GetByContactAsync(Guid contactId, CancellationToken ct);
    Task<Dispatch?> GetByIdAsync(Guid id, CancellationToken ct);
    Task AddAsync(Dispatch dispatch, CancellationToken ct);
    Task<bool> TryUpdateAsync(Dispatch dispatch, ulong expectedVersion, CancellationToken ct);
}

public interface IDepartmentInbox
{
    Task<bool> ExistsForDispatchAsync(Guid dispatchId, CancellationToken ct);
    Task<DepartmentWorkItem> AddAsync(DepartmentWorkItem item, CancellationToken ct);
    Task<DepartmentWorkItem?> GetByIdAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyList<DepartmentWorkItem>> ListAsync(Guid departmentId, int pageSize, DateTime? afterAvailableAt, Guid? afterId, CancellationToken ct);
}

public interface IProcessingOperationRepository
{
    Task<ProcessingOperation?> GetActiveAsync(Guid contactId, ProcessingStage stage, CancellationToken ct);
    Task<ProcessingOperation?> GetByGenerationAsync(Guid contactId, ProcessingStage stage, int generation, CancellationToken ct);
    Task AddAsync(ProcessingOperation operation, CancellationToken ct);
    Task<bool> TryUpdateAsync(ProcessingOperation operation, ulong expectedVersion, CancellationToken ct);
    Task<IReadOnlyList<ProcessingOperation>> GetPendingAsync(DateTime nowUtc, int max, CancellationToken ct);
    Task<IReadOnlyList<ProcessingOperation>> GetExpiredLeasesAsync(DateTime nowUtc, int max, CancellationToken ct);
}

public interface IReviewRepository
{
    Task<Review?> GetByOperationIdAsync(Guid operationId, CancellationToken ct);
    Task AddAsync(Review review, CancellationToken ct);
}

public interface IRecoveryRepository
{
    Task<RecoveryRequest?> GetByOperationIdAsync(Guid operationId, CancellationToken ct);
    Task AddAsync(RecoveryRequest recoveryRequest, CancellationToken ct);
}

public interface IUnitOfWork
{
    Task<int> SaveChangesAsync(CancellationToken ct);
    Task BeginTransactionAsync(CancellationToken ct);
    Task CommitAsync(CancellationToken ct);
    Task RollbackAsync(CancellationToken ct);
}

public interface IClock
{
    DateTime UtcNow { get; }
}

public sealed class SystemClock : IClock
{
    public DateTime UtcNow => DateTime.UtcNow;
}

/// <summary>Authenticated identity derived from trusted claims.</summary>
public sealed record AuthenticatedIdentity(
    string SubjectId,
    string? CustomerId,
    IReadOnlyCollection<string> Roles,
    IReadOnlyCollection<string> DepartmentIds)
{
    public bool IsOperator => Roles.Contains("operator", StringComparer.OrdinalIgnoreCase);
    public bool IsAgent => Roles.Contains("agent", StringComparer.OrdinalIgnoreCase);
    public bool IsCustomer => Roles.Contains("customer", StringComparer.OrdinalIgnoreCase);
}

public interface IIdentityProvider
{
    AuthenticatedIdentity GetCurrent();
}