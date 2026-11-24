using LozefMessageCatalogService.Core.Domain.Contacts;

namespace LozefMessageCatalogService.Core.Application.Ports;

public sealed record ContactListItem(
    Guid Id,
    Guid? DepartmentId,
    string? CategoryCode,
    Priority? Priority,
    string? Subject,
    ContactStatus Status,
    DateTime ReceivedAt);

public sealed record CatalogFilter(
    Guid? DepartmentId,
    string? Category,
    Priority? Priority,
    ContactStatus? Status,
    DateTime? ReceivedFrom,
    DateTime? ReceivedTo,
    IReadOnlyCollection<string>? DepartmentScope,
    string? CustomerScope);

public sealed record ContactPage(IReadOnlyList<ContactListItem> Items, string? NextCursor);

public interface IContactQueryRepository
{
    Task<ContactPage> ListAsync(CatalogFilter filter, int pageSize, string? cursor, CancellationToken ct);
}

public sealed record ContactDetails(
    Guid Id,
    string CustomerId,
    string Content,
    DateTime ReceivedAt,
    ContactStatus Status,
    ulong Version,
    ClassificationView? Classification,
    Guid? DepartmentId,
    string? FailureCode);

public sealed record ClassificationView(
    string Category,
    Priority Priority,
    string Subject,
    DateTime? DateTime,
    DateTime? ClassifiedAt,
    string? Source);

public interface IContactDetailsRepository
{
    Task<ContactDetails?> GetAsync(Guid id, CancellationToken ct);
}