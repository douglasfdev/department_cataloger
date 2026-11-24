using FluentAssertions;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Domain.Departments;
using LozefMessageCatalogService.IntegrationTests.Fixtures;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LozefMessageCatalogService.IntegrationTests.Repositories;

[Collection("IntegrationTests")]
public class DepartmentRepositoryTests
{
    private readonly IDepartmentRepository _repository;
    private readonly IUnitOfWork _unitOfWork;

    public DepartmentRepositoryTests(IntegrationTestFixture fixture)
    {
        _repository = fixture.ServiceProvider.GetRequiredService<IDepartmentRepository>();
        _unitOfWork = fixture.ServiceProvider.GetRequiredService<IUnitOfWork>();
    }

    [Fact]
    public async Task GetByIdAsync_ExistingDepartment_ShouldReturnDepartment()
    {
        // Arrange - departments are seeded via migration
        var dept = await _repository.GetByCodeAsync("SUP", CancellationToken.None);
        dept.Should().NotBeNull();

        // Act
        var found = await _repository.GetByIdAsync(dept!.Id, CancellationToken.None);

        // Assert
        found.Should().NotBeNull();
        found!.Code.Should().Be("SUP");
        found.Name.Should().Be("Support");
        found.Active.Should().BeTrue();
    }

    [Fact]
    public async Task GetByCodeAsync_ExistingCode_ShouldReturnDepartment()
    {
        // Act
        var found = await _repository.GetByCodeAsync("SUP", CancellationToken.None);

        // Assert
        found.Should().NotBeNull();
        found!.Code.Should().Be("SUP");
    }

    [Fact]
    public async Task GetCategoryAsync_ExistingCategory_ShouldReturnCategory()
    {
        // Act
        var category = await _repository.GetCategoryAsync("TECH", CancellationToken.None);

        // Assert
        category.Should().NotBeNull();
        category!.Code.Should().Be("TECH");
    }

    [Fact]
    public async Task CategoryEnabledAsync_EnabledCategory_ShouldReturnTrue()
    {
        // Act
        var enabled = await _repository.CategoryEnabledAsync("TECH", CancellationToken.None);

        // Assert
        enabled.Should().BeTrue();
    }

    [Fact]
    public async Task GetEnabledCategoriesAsync_ShouldReturnEnabledCategories()
    {
        // Act
        var categories = await _repository.GetEnabledCategoriesAsync(CancellationToken.None);

        // Assert
        categories.Should().NotBeEmpty();
        categories.Should().Contain(c => c.Code == "TECH");
    }
}