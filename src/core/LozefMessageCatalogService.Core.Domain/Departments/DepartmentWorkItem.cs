using LozefMessageCatalogService.Core.Domain.Common;
using LozefMessageCatalogService.Core.Domain.Contacts;

namespace LozefMessageCatalogService.Core.Domain.Departments;

/// <summary>
/// Business delivery effect: one work item per dispatch. Created in the same transaction
/// that confirms the dispatch and marks the contact as forwarded.
/// </summary>
public sealed class DepartmentWorkItem : Entity
{
    public Guid Id { get; private set; }
    public Guid DispatchId { get; private set; }
    public Guid ContactId { get; private set; }
    public Guid DepartmentId { get; private set; }
    public DateTime AvailableAt { get; private set; }

    // Denormalized classification for department listing
    public string CategoryCode { get; private set; } = string.Empty;
    public Priority Priority { get; private set; }
    public string Subject { get; private set; } = string.Empty;

    public bool Read { get; private set; }

    private DepartmentWorkItem() { }

    private DepartmentWorkItem(
        Guid id,
        Guid dispatchId,
        Guid contactId,
        Guid departmentId,
        string categoryCode,
        Priority priority,
        string subject,
        DateTime availableAtUtc)
    {
        Id = id;
        DispatchId = dispatchId;
        ContactId = contactId;
        DepartmentId = departmentId;
        CategoryCode = categoryCode;
        Priority = priority;
        Subject = subject;
        AvailableAt = availableAtUtc;
        Version = 1;
    }

    public static DepartmentWorkItem Create(
        Guid id,
        Guid dispatchId,
        Guid contactId,
        Guid departmentId,
        string categoryCode,
        Priority priority,
        string subject,
        DateTime availableAtUtc)
    {
        if (dispatchId == Guid.Empty) throw new DomainException("work_item_dispatch_required", "DispatchId is required.");
        if (contactId == Guid.Empty) throw new DomainException("work_item_contact_required", "ContactId is required.");
        if (departmentId == Guid.Empty) throw new DomainException("work_item_department_required", "DepartmentId is required.");
        if (string.IsNullOrWhiteSpace(categoryCode)) throw new DomainException("work_item_category_required", "CategoryCode is required.");
        if (string.IsNullOrWhiteSpace(subject)) throw new DomainException("work_item_subject_required", "Subject is required.");

        return new DepartmentWorkItem(
            id, dispatchId, contactId, departmentId, categoryCode, priority, subject,
            DateTime.SpecifyKind(availableAtUtc, DateTimeKind.Utc));
    }

    public void MarkRead() { Read = true; Version++; }
}