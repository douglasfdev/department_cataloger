using FluentAssertions;
using LozefMessageCatalogService.Core.Application.Policies;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Domain.Contacts;
using LozefMessageCatalogService.Core.Domain.Departments;
using LozefMessageCatalogService.UnitTests.Common;
using Xunit;

namespace LozefMessageCatalogService.UnitTests.Application;

public class AutomaticClassificationPolicyTests
{
    private readonly AutomaticClassificationPolicy _policy = new();

    [Fact]
    public void ShouldRouteAutomatically_ConfidentClassificationWithEnabledCategoryAndActiveDepartment_ShouldReturnTrue()
    {
        // Arrange - v2-shaped result with problemId, catalogVersion, confidence, reasonCode=classified
        var result = new ClassificationResult(
            false, "TECH", Priority.Normal, "Technical Issue", null,
            ReasonCode: "classified", Confidence: 0.9, ProblemId: Guid.NewGuid(), "1.0.0");
        var category = TestDataBuilder.ACategory()
            .WithCode("TECH")
            .WithEnabled(true)
            .Build();
        var department = TestDataBuilder.ADepartment()
            .WithId(category.DepartmentId)
            .WithActive(true)
            .Build();

        // Act
        var shouldRoute = _policy.ShouldRouteAutomatically(result, result.CategoryCode, category.Enabled, department.Active);

        // Assert
        shouldRoute.Should().BeTrue();
    }

    [Fact]
    public void ShouldRouteAutomatically_NeedsReview_ShouldReturnFalse()
    {
        // Arrange
        var result = new ClassificationResult(true, null, null, null, "Low confidence");
        var category = TestDataBuilder.ACategory()
            .WithCode("TECH")
            .WithEnabled(true)
            .Build();
        var department = TestDataBuilder.ADepartment()
            .WithId(category.DepartmentId)
            .WithActive(true)
            .Build();

        // Act
        var shouldRoute = _policy.ShouldRouteAutomatically(result, result.CategoryCode, category.Enabled, department.Active);

        // Assert
        shouldRoute.Should().BeFalse();
    }

    [Fact]
    public void ShouldRouteAutomatically_CategoryDisabled_ShouldReturnFalse()
    {
        // Arrange
        var result = new ClassificationResult(false, "TECH", Priority.Normal, "Technical Issue", null);
        var category = TestDataBuilder.ACategory()
            .WithCode("TECH")
            .WithEnabled(false)
            .Build();
        var department = TestDataBuilder.ADepartment()
            .WithId(category.DepartmentId)
            .WithActive(true)
            .Build();

        // Act
        var shouldRoute = _policy.ShouldRouteAutomatically(result, result.CategoryCode, category.Enabled, department.Active);

        // Assert
        shouldRoute.Should().BeFalse();
    }

    [Fact]
    public void ShouldRouteAutomatically_DepartmentInactive_ShouldReturnFalse()
    {
        // Arrange
        var result = new ClassificationResult(false, "TECH", Priority.Normal, "Technical Issue", null);
        var category = TestDataBuilder.ACategory()
            .WithCode("TECH")
            .WithEnabled(true)
            .Build();
        var department = TestDataBuilder.ADepartment()
            .WithId(category.DepartmentId)
            .WithActive(false)
            .Build();

        // Act
        var shouldRoute = _policy.ShouldRouteAutomatically(result, result.CategoryCode, category.Enabled, department.Active);

        // Assert
        shouldRoute.Should().BeFalse();
    }

    [Fact]
    public void ShouldRouteAutomatically_NullCategoryCode_ShouldReturnFalse()
    {
        // Arrange
        var result = new ClassificationResult(false, null, Priority.Normal, "Subject", null);
        var category = TestDataBuilder.ACategory()
            .WithCode("TECH")
            .WithEnabled(true)
            .Build();
        var department = TestDataBuilder.ADepartment()
            .WithId(category.DepartmentId)
            .WithActive(true)
            .Build();

        // Act
        var shouldRoute = _policy.ShouldRouteAutomatically(result, result.CategoryCode, category.Enabled, department.Active);

        // Assert
        shouldRoute.Should().BeFalse();
    }
}

public class HumanReviewPolicyTests
{
    private readonly HumanReviewPolicy _policy = new();

    [Fact]
    public void EnsureReviewable_ContactInPendingReview_ShouldPass()
    {
        // Arrange
        var contact = TestDataBuilder.AContact()
            .WithStatus(ContactStatus.PendingReview)
            .Build();

        // Act
        var act = () => _policy.EnsureReviewable(contact);

        // Assert
        act.Should().NotThrow();
    }

    [Fact]
    public void EnsureReviewable_ContactNotInPendingReview_ShouldThrow()
    {
        // Arrange
        var contact = TestDataBuilder.AContact()
            .WithStatus(ContactStatus.Received)
            .Build();

        // Act
        var act = () => _policy.EnsureReviewable(contact);

        // Assert
        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*PendingReview*");
    }

    [Fact]
    public void EnsureCategoryActive_ValidCategoryAndDepartment_ShouldPass()
    {
        // Arrange
        var category = TestDataBuilder.ACategory()
            .WithCode("TECH")
            .WithEnabled(true)
            .Build();
        var department = TestDataBuilder.ADepartment()
            .WithId(category.DepartmentId)
            .WithActive(true)
            .Build();

        // Act
        var act = () => _policy.EnsureCategoryActive(category.Code, category.Enabled, department.Active);

        // Assert
        act.Should().NotThrow();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void EnsureCategoryActive_EmptyCategoryCode_ShouldThrow(string categoryCode)
    {
        // Arrange
        var category = TestDataBuilder.ACategory().Build();
        var department = TestDataBuilder.ADepartment().Build();

        // Act
        var act = () => _policy.EnsureCategoryActive(categoryCode, category.Enabled, department.Active);

        // Assert
        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Category is required*");
    }

    [Fact]
    public void EnsureCategoryActive_DisabledCategory_ShouldThrow()
    {
        // Arrange
        var category = TestDataBuilder.ACategory()
            .WithCode("TECH")
            .WithEnabled(false)
            .Build();
        var department = TestDataBuilder.ADepartment()
            .WithId(category.DepartmentId)
            .WithActive(true)
            .Build();

        // Act
        var act = () => _policy.EnsureCategoryActive(category.Code, category.Enabled, department.Active);

        // Assert
        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*category is not enabled*");
    }

    [Fact]
    public void EnsureCategoryActive_InactiveDepartment_ShouldThrow()
    {
        // Arrange
        var category = TestDataBuilder.ACategory()
            .WithCode("TECH")
            .WithEnabled(true)
            .Build();
        var department = TestDataBuilder.ADepartment()
            .WithId(category.DepartmentId)
            .WithActive(false)
            .Build();

        // Act
        var act = () => _policy.EnsureCategoryActive(category.Code, category.Enabled, department.Active);

        // Assert
        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*department is not active*");
    }
}