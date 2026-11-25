using LozefMessageCatalogService.Core.Domain.Common;
using LozefMessageCatalogService.Core.Domain.Contacts;

namespace LozefMessageCatalogService.Core.Domain.Departments;

public sealed class Dispatch : Entity
{
    public Guid Id { get; private set; }
    public Guid ContactId { get; private set; }
    public Guid DepartmentId { get; private set; }
    public ulong ExpectedContactVersion { get; private set; }
    public DispatchStatus Status { get; private set; }
    public DateTime? ConfirmedAt { get; private set; }
    public string? SafeFailureCode { get; private set; }

    private Dispatch() { }

    private Dispatch(Guid id, Guid contactId, Guid departmentId, ulong expectedContactVersion)
    {
        Id = id;
        ContactId = contactId;
        DepartmentId = departmentId;
        ExpectedContactVersion = expectedContactVersion;
        Status = DispatchStatus.Pending;
        Version = 1;
    }

    public static Dispatch Create(Guid id, Guid contactId, Guid departmentId, ulong expectedContactVersion)
    {
        if (contactId == Guid.Empty) throw new DomainException("dispatch_contact_required", "ContactId is required.");
        if (departmentId == Guid.Empty) throw new DomainException("dispatch_department_required", "DepartmentId is required.");
        return new Dispatch(id, contactId, departmentId, expectedContactVersion);
    }

    public void UpdateDestination(Guid departmentId, ulong expectedContactVersion)
    {
        if (Status is DispatchStatus.Confirmed or DispatchStatus.Failed)
            throw new DomainException("invalid_transition", $"Cannot update a {Status} dispatch.");
        DepartmentId = departmentId;
        ExpectedContactVersion = expectedContactVersion;
        Version++;
    }

    public void Confirm(DateTime confirmedAtUtc)
    {
        if (Status == DispatchStatus.Confirmed)
            throw new DomainException("dispatch_already_confirmed", "Dispatch is already confirmed.");
        if (Status == DispatchStatus.Failed)
            throw new DomainException("invalid_transition", "Cannot confirm a failed dispatch.");
        Status = DispatchStatus.Confirmed;
        ConfirmedAt = DateTime.SpecifyKind(confirmedAtUtc, DateTimeKind.Utc);
        Version++;
    }

    public void MoveToReview()
    {
        if (Status == DispatchStatus.Confirmed)
            throw new DomainException("invalid_transition", "Cannot review a confirmed dispatch.");
        Status = DispatchStatus.Review;
        Version++;
    }

    public void Fail()
    {
        if (Status == DispatchStatus.Confirmed)
            throw new DomainException("invalid_transition", "Cannot fail a confirmed dispatch.");
        Status = DispatchStatus.Failed;
        Version++;
    }

    public void Fail(string safeFailureCode)
    {
        if (Status == DispatchStatus.Confirmed)
            throw new DomainException("invalid_transition", "Cannot fail a confirmed dispatch.");
        Status = DispatchStatus.Failed;
        SafeFailureCode = safeFailureCode;
        Version++;
    }
}

public enum DispatchStatus
{
    Pending,
    Confirmed,
    Review,
    Failed
}