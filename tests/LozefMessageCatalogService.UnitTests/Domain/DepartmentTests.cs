using FluentAssertions;
using LozefMessageCatalogService.Core.Domain.Common;
using LozefMessageCatalogService.Core.Domain.Departments;
using LozefMessageCatalogService.UnitTests.Common;
using Xunit;

namespace LozefMessageCatalogService.UnitTests.Domain;

public class DepartmentTests
{
    [Fact]
    public void Create_ValidInput_ShouldCreateDepartment()
    {
        // Act
        var dept = TestDataBuilder.ADepartment().Build();

        // Assert
        dept.Should().NotBeNull();
        dept.Id.Should().NotBe(Guid.Empty);
        dept.Code.Should().Be("SUP");
        dept.Name.Should().Be("Support");
        dept.Active.Should().BeTrue();
        dept.Version.Should().Be(1);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_EmptyCode_ShouldThrow(string code)
    {
        // Act
        var act = () => TestDataBuilder.ADepartment()
            .WithCode(code)
            .Build();

        // Assert
        act.Should().Throw<DomainException>()
            .Where(e => e.Code == "department_code_invalid");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_EmptyName_ShouldThrow(string name)
    {
        // Act
        var act = () => TestDataBuilder.ADepartment()
            .WithName(name)
            .Build();

        // Assert
        act.Should().Throw<DomainException>()
            .Where(e => e.Code == "department_name_invalid");
    }

    [Fact]
    public void Rename_ValidName_ShouldUpdateName()
    {
        // Arrange
        var dept = TestDataBuilder.ADepartment().Build();

        // Act
        dept.Rename("New Support");

        // Assert
        dept.Name.Should().Be("New Support");
        dept.Version.Should().Be(2);
    }

    [Fact]
    public void Activate_ShouldSetActiveTrue()
    {
        // Arrange
        var dept = TestDataBuilder.ADepartment()
            .WithActive(false)
            .Build();

        // Act
        dept.Activate();

        // Assert
        dept.Active.Should().BeTrue();
        dept.Version.Should().Be(3); // Create(1) -> Deactivate(2) -> Activate(3)
    }

    [Fact]
    public void Deactivate_ShouldSetActiveFalse()
    {
        // Arrange
        var dept = TestDataBuilder.ADepartment()
            .WithActive(true)
            .Build();

        // Act
        dept.Deactivate();

        // Assert
        dept.Active.Should().BeFalse();
        dept.Version.Should().Be(2);
    }
}

public class CategoryTests
{
    [Fact]
    public void Create_ValidInput_ShouldCreateCategory()
    {
        // Act
        var category = TestDataBuilder.ACategory().Build();

        // Assert
        category.Should().NotBeNull();
        category.Code.Should().Be("TECH");
        category.Name.Should().Be("Technical Support");
        category.Description.Should().Be("Technical support issues");
        category.Enabled.Should().BeTrue();
        category.DepartmentId.Should().NotBe(Guid.Empty);
        category.Version.Should().Be(1);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_EmptyCode_ShouldThrow(string code)
    {
        // Act
        var act = () => TestDataBuilder.ACategory()
            .WithCode(code)
            .Build();

        // Assert
        act.Should().Throw<DomainException>()
            .Where(e => e.Code == "category_code_invalid");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_EmptyName_ShouldThrow(string name)
    {
        // Act
        var act = () => TestDataBuilder.ACategory()
            .WithName(name)
            .Build();

        // Assert
        act.Should().Throw<DomainException>()
            .Where(e => e.Code == "category_name_invalid");
    }

    [Fact]
    public void Create_EmptyDepartmentId_ShouldThrow()
    {
        // Act
        var act = () => TestDataBuilder.ACategory()
            .WithDepartmentId(Guid.Empty)
            .Build();

        // Assert
        act.Should().Throw<DomainException>()
            .Where(e => e.Code == "category_department_required");
    }

    [Fact]
    public void Enable_ShouldSetEnabledTrue()
    {
        // Arrange
        var category = TestDataBuilder.ACategory()
            .WithEnabled(false)
            .Build();

        // Act
        category.Enable();

        // Assert
        category.Enabled.Should().BeTrue();
        category.Version.Should().Be(2);
    }

    [Fact]
    public void Disable_ShouldSetEnabledFalse()
    {
        // Arrange
        var category = TestDataBuilder.ACategory()
            .WithEnabled(true)
            .Build();

        // Act
        category.Disable();

        // Assert
        category.Enabled.Should().BeFalse();
        category.Version.Should().Be(2);
    }

    [Fact]
    public void Reassign_ValidDepartment_ShouldUpdateDepartmentId()
    {
        // Arrange
        var category = TestDataBuilder.ACategory().Build();
        var newDeptId = Guid.NewGuid();

        // Act
        category.Reassign(newDeptId);

        // Assert
        category.DepartmentId.Should().Be(newDeptId);
        category.Version.Should().Be(2);
    }
}