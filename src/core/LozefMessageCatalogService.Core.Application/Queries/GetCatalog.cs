using LozefMessageCatalogService.Core.Application.Errors;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Domain.Contacts;

namespace LozefMessageCatalogService.Core.Application.Queries;

public sealed class GetCatalog(
    IContactQueryRepository repository,
    IContactDetailsRepository detailsRepository)
{
    public Task<ContactPage> ListAsync(
        AuthenticatedIdentity identity,
        CatalogFilter filter,
        int pageSize,
        string? cursor,
        CancellationToken ct)
    {
        pageSize = Math.Clamp(pageSize, 1, 100);

        if (filter.ReceivedFrom is not null && filter.ReceivedTo is not null && filter.ReceivedFrom > filter.ReceivedTo)
            throw new ValidationException("invalid_interval", "receivedFrom must be <= receivedTo.");

        // Authorize before filtering: customers cannot list, agents only their departments.
        if (identity.IsCustomer && !identity.IsOperator && !identity.IsAgent)
            throw new ForbiddenException("listing_forbidden", "Listing is restricted to agents and operators.");

        var scoped = filter with
        {
            CustomerScope = null,
            DepartmentScope = identity.IsOperator
                ? null
                : identity.DepartmentIds.Count == 0 ? filter.DepartmentScope : identity.DepartmentIds
        };

        return repository.ListAsync(scoped, pageSize, cursor, ct);
    }

    public async Task<ContactDetails> GetDetailsAsync(AuthenticatedIdentity identity, Guid contactId, CancellationToken ct)
    {
        var details = await detailsRepository.GetAsync(contactId, ct)
            ?? throw new NotFoundException("Contact not found.");

        if (identity.IsCustomer && !identity.IsOperator)
        {
            if (!string.Equals(details.CustomerId, identity.CustomerId, StringComparison.Ordinal))
                throw new NotFoundException("Contact not found.");
        }
        else if (!identity.IsOperator)
        {
            if (details.DepartmentId is null || !identity.DepartmentIds.Contains(details.DepartmentId.Value.ToString()))
                throw new NotFoundException("Contact not found.");
        }

        return details;
    }
}

public sealed class GetContactHistory(IEventHistory history)
{
    public Task<HistoryPage> ExecuteAsync(AuthenticatedIdentity identity, Guid contactId, int pageSize, ulong? cursor, CancellationToken ct)
    {
        if (identity.IsCustomer && !identity.IsOperator && !identity.IsAgent)
            throw new ForbiddenException("history_forbidden", "History is restricted to agents and operators.");

        pageSize = Math.Clamp(pageSize, 1, 100);
        return history.GetAsync(contactId, pageSize, cursor, ct);
    }
}