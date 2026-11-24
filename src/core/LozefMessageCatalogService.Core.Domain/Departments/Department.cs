using LozefMessageCatalogService.Core.Domain.Common;
using LozefMessageCatalogService.Core.Domain.Contacts;

namespace LozefMessageCatalogService.Core.Domain.Departments;

public sealed class Department : Entity
{
    public Guid Id { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public bool Active { get; private set; }

    private Department() { }

    private Department(Guid id, string code, string name)
    {
        Id = id;
        Code = code;
        Name = name;
        Active = true;
        Version = 1;
    }

    public static Department Create(Guid id, string code, string name)
    {
        if (!Text.IsValid(code, 1, 50))
            throw new DomainException("department_code_invalid", "Code must be 1-50 characters.");
        if (!Text.IsValid(name, 1, 120))
            throw new DomainException("department_name_invalid", "Name must be 1-120 characters.");
        return new Department(id, code, name);
    }

    public void Rename(string name)
    {
        if (!Text.IsValid(name, 1, 120))
            throw new DomainException("department_name_invalid", "Name must be 1-120 characters.");
        Name = name;
        Version++;
    }

    public void Activate() { Active = true; Version++; }

    public void Deactivate() { Active = false; Version++; }
}