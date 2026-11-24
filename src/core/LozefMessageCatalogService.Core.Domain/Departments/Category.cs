using LozefMessageCatalogService.Core.Domain.Common;
using LozefMessageCatalogService.Core.Domain.Contacts;

namespace LozefMessageCatalogService.Core.Domain.Departments;

public sealed class Category : Entity
{
    /// <summary>Code is the primary key (up to 50 chars).</summary>
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public bool Enabled { get; private set; }
    public Guid DepartmentId { get; private set; }

    private Category() { }

    private Category(string code, string name, string? description, Guid departmentId, bool enabled)
    {
        Code = code;
        Name = name;
        Description = description;
        DepartmentId = departmentId;
        Enabled = enabled;
        Version = 1;
    }

    public static Category Create(string code, string name, string? description, Guid departmentId, bool enabled = true)
    {
        if (!Text.IsValid(code, 1, 50))
            throw new DomainException("category_code_invalid", "Code must be 1-50 characters.");
        if (!Text.IsValid(name, 1, 120))
            throw new DomainException("category_name_invalid", "Name must be 1-120 characters.");
        if (!Text.HasMaxLength(description, 1000))
            throw new DomainException("category_description_invalid", "Description must be at most 1000 characters.");
        if (departmentId == Guid.Empty)
            throw new DomainException("category_department_required", "A category must reference exactly one department.");

        return new Category(code, name, Text.TrimOrNull(description), departmentId, enabled);
    }

    public void Enable() { Enabled = true; Version++; }

    public void Disable() { Enabled = false; Version++; }

    public void Reassign(Guid departmentId)
    {
        if (departmentId == Guid.Empty)
            throw new DomainException("category_department_required", "A category must reference exactly one department.");
        DepartmentId = departmentId;
        Version++;
    }

    /// <summary>
    /// Validates that this category can be enabled (has exactly one active department).
    /// Called by administration use case when enabling category.
    /// </summary>
    public void ValidateCanEnable(Department department)
    {
        if (!department.Active)
            throw new DomainException("category_department_inactive", "Cannot enable category: referenced department is not active.");

        if (DepartmentId != department.Id)
            throw new DomainException("category_department_mismatch", "Category department does not match provided department.");
    }
}