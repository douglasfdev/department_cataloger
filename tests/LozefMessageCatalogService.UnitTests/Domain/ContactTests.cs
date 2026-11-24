using FluentAssertions;
using LozefMessageCatalogService.Core.Domain.Common;
using LozefMessageCatalogService.Core.Domain.Contacts;
using LozefMessageCatalogService.UnitTests.Common;
using Xunit;

namespace LozefMessageCatalogService.UnitTests.Domain;

public class ContactTests
{
    [Fact]
    public void Create_ValidInput_ShouldCreateContact()
    {
        // Act
        var contact = TestDataBuilder.AContact().Build();

        // Assert
        contact.Should().NotBeNull();
        contact.Id.Should().NotBe(Guid.Empty);
        contact.CustomerId.Should().Be("cust-123");
        contact.Channel.Should().Be("email");
        contact.SourceMessageId.Should().Be("msg-001");
        contact.Content.Should().Be("Test message content");
        contact.Status.Should().Be(ContactStatus.Received);
        contact.Version.Should().Be(1);
        contact.ContentHash.Should().NotBeNullOrEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_EmptyCustomerId_ShouldThrow(string customerId)
    {
        // Act
        var act = () => TestDataBuilder.AContact()
            .WithCustomerId(customerId)
            .Build();

        // Assert
        act.Should().Throw<DomainException>()
            .Where(e => e.Code == "customer_id_required");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_EmptyContent_ShouldThrow(string content)
    {
        // Act
        var act = () => TestDataBuilder.AContact()
            .WithContent(content)
            .Build();

        // Assert
        act.Should().Throw<DomainException>()
            .Where(e => e.Code == "content_invalid");
    }

    [Fact]
    public void MarkAnalyzing_FromReceived_ShouldChangeStatus()
    {
        // Arrange
        var contact = TestDataBuilder.AContact().Build();

        // Act
        contact.MarkAnalyzing();

        // Assert
        contact.Status.Should().Be(ContactStatus.Analyzing);
        contact.Version.Should().Be(2);
    }

    [Fact]
    public void MarkAnalyzing_FromAnalyzing_ShouldThrow()
    {
        // Arrange
        var contact = TestDataBuilder.AContact().Build();
        contact.MarkAnalyzing();

        // Act
        var act = () => contact.MarkAnalyzing();

        // Assert
        act.Should().Throw<DomainException>()
            .Where(e => e.Code == "invalid_transition");
    }

    [Fact]
    public void ApplyClassification_Valid_ShouldSetClassificationAndChangeStatus()
    {
        // Arrange
        var contact = TestDataBuilder.AContact().Build();
        contact.MarkAnalyzing();

        // Act
        contact.ApplyClassification("TECH", Priority.High, "Technical Issue", "automatic", Guid.NewGuid(), DateTime.UtcNow);

        // Assert
        contact.CategoryCode.Should().Be("TECH");
        contact.Priority.Should().Be(Priority.High);
        contact.Subject.Should().Be("Technical Issue");
        contact.ClassificationSource.Should().Be("automatic");
        contact.Status.Should().Be(ContactStatus.AwaitingDispatch);
        contact.Version.Should().Be(3);
    }

    [Fact]
    public void MoveToPendingReview_ShouldChangeStatus()
    {
        // Arrange
        var contact = TestDataBuilder.AContact().Build();
        contact.MarkAnalyzing();

        // Act
        contact.MoveToPendingReview();

        // Assert
        contact.Status.Should().Be(ContactStatus.PendingReview);
        contact.Version.Should().Be(3);
    }

    [Fact]
    public void MarkForwarded_FromAwaitingDispatch_ShouldChangeStatus()
    {
        // Arrange
        var contact = TestDataBuilder.AContact().Build();
        contact.MarkAnalyzing();
        contact.ApplyClassification("TECH", Priority.Normal, "Subject", "automatic", Guid.NewGuid(), DateTime.UtcNow);

        // Act
        contact.MarkForwarded();

        // Assert
        contact.Status.Should().Be(ContactStatus.Forwarded);
        contact.Version.Should().Be(4);
    }

    [Fact]
    public void MarkFailed_ShouldChangeStatus()
    {
        // Arrange
        var contact = TestDataBuilder.AContact().Build();

        // Act
        contact.MarkFailed();

        // Assert
        contact.Status.Should().Be(ContactStatus.Failed);
        contact.Version.Should().Be(2);
    }

    [Fact]
    public void RecoverForReprocess_FromFailed_ShouldResetToReceived()
    {
        // Arrange
        var contact = TestDataBuilder.AContact().Build();
        contact.MarkFailed();

        // Act
        contact.RecoverForReprocess();

        // Assert
        contact.Status.Should().Be(ContactStatus.Received);
        contact.Version.Should().Be(3);
    }

    [Fact]
    public void RecoverForReprocess_FromFailedWithClassification_ShouldResetToAwaitingDispatch()
    {
        // Arrange
        var contact = TestDataBuilder.AContact().Build();
        contact.MarkAnalyzing();
        contact.ApplyClassification("TECH", Priority.Normal, "Subject", "automatic", Guid.NewGuid(), DateTime.UtcNow);
        contact.MarkFailed();

        // Act
        contact.RecoverForReprocess();

        // Assert
        contact.Status.Should().Be(ContactStatus.AwaitingDispatch);
    }

    [Fact]
    public void IsExpired_AfterExpiryDate_ShouldReturnTrue()
    {
        // Arrange
        var past = DateTime.UtcNow.AddDays(-100);
        var contact = TestDataBuilder.AContact()
            .WithReceivedAt(past)
            .Build();

        // Act
        var expired = contact.IsExpired(DateTime.UtcNow);

        // Assert
        expired.Should().BeTrue();
    }

    [Fact]
    public void IdempotentCreate_SameIdentity_ShouldProduceSameContentHash()
    {
        // Arrange
        var content = "Same content";

        // Act
        var contact1 = TestDataBuilder.AContact()
            .WithContent(content)
            .Build();
        var contact2 = TestDataBuilder.AContact()
            .WithContent(content)
            .Build();

        // Assert
        contact1.ContentHash.Should().Be(contact2.ContentHash);
    }
}