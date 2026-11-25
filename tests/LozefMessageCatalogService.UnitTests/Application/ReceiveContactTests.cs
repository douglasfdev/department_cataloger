using FluentAssertions;
using LozefMessageCatalogService.Core.Application.Errors;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Application.UseCases;
using LozefMessageCatalogService.Core.Domain.Common;
using LozefMessageCatalogService.Core.Domain.Contacts;
using LozefMessageCatalogService.Core.Domain.Events;
using LozefMessageCatalogService.UnitTests.Common;
using Moq;
using System.Text.Json;
using Xunit;

namespace LozefMessageCatalogService.UnitTests.Application;

public class ReceiveContactTests
{
    private readonly Mock<IContactRepository> _contactRepo;
    private readonly Mock<IEventHandoffStore> _handoffStore;
    private readonly Mock<IProcessingOperationRepository> _operations;
    private readonly Mock<IOperationalOccurrenceStore> _occurrences;
    private readonly Mock<IUnitOfWork> _unitOfWork;
    private readonly Mock<IClock> _clock;
    private readonly ReceiveContact _useCase;

    public ReceiveContactTests()
    {
        _contactRepo = new Mock<IContactRepository>();
        _handoffStore = new Mock<IEventHandoffStore>();
        _operations = new Mock<IProcessingOperationRepository>();
        _occurrences = new Mock<IOperationalOccurrenceStore>();
        _unitOfWork = new Mock<IUnitOfWork>();
        _clock = new Mock<IClock>();

        _clock.Setup(c => c.UtcNow).Returns(DateTime.UtcNow);

        _useCase = new ReceiveContact(
            _contactRepo.Object,
            _handoffStore.Object,
            _operations.Object,
            _occurrences.Object,
            _unitOfWork.Object,
            _clock.Object);
    }

    [Fact]
    public async Task ExecuteAsync_NewContact_ShouldCreateAndReturnCreated()
    {
        // Arrange
        var customerId = "cust-123";
        var channel = "email";
        var sourceMessageId = "msg-001";
        var content = "Test message";
        var now = DateTime.UtcNow;

        _clock.Setup(c => c.UtcNow).Returns(now);
        _contactRepo.Setup(r => r.FindByIdentityAsync(customerId, channel, sourceMessageId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Contact?)null);

        var createdContact = TestDataBuilder.AContact()
            .WithCustomerId(customerId)
            .WithChannel(channel)
            .WithSourceMessageId(sourceMessageId)
            .WithContent(content)
            .WithReceivedAt(now)
            .Build();

        _contactRepo.Setup(r => r.CreateAsync(It.IsAny<Contact>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CreateContactResult(createdContact, true));

        _handoffStore.Setup(h => h.CreatePendingAsync(It.IsAny<OutboundEvent>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Guid.NewGuid());

        _unitOfWork.Setup(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _unitOfWork.Setup(u => u.CommitAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        // Act
        var command = new ReceiveContactCommand(customerId, channel, sourceMessageId, content);
        var result = await _useCase.ExecuteAsync(command, CancellationToken.None);

        // Assert
        result.Should().NotBeNull();
        result.Created.Should().BeTrue();
        result.ContactId.Should().Be(createdContact.Id);
        result.Status.Should().Be(ContactStatus.Received);
        result.ReceivedAt.Should().Be(now);

        _contactRepo.Verify(r => r.CreateAsync(It.IsAny<Contact>(), It.IsAny<CancellationToken>()), Times.Once);
        _handoffStore.Verify(h => h.CreatePendingAsync(It.Is<OutboundEvent>(e => e.EventType == CatalogEventTypes.ContactReceived), It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWork.Verify(u => u.CommitAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ExecuteAsync_DuplicateContact_ShouldReturnExisting()
    {
        // Arrange
        var customerId = "cust-123";
        var channel = "email";
        var sourceMessageId = "msg-001";
        var content = "Test message";
        var now = DateTime.UtcNow;

        _clock.Setup(c => c.UtcNow).Returns(now);

        var existingContact = TestDataBuilder.AContact()
            .WithCustomerId(customerId)
            .WithChannel(channel)
            .WithSourceMessageId(sourceMessageId)
            .WithContent(content)
            .WithReceivedAt(now)
            .Build();

        _contactRepo.Setup(r => r.FindByIdentityAsync(customerId, channel, sourceMessageId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingContact);

        _unitOfWork.Setup(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _unitOfWork.Setup(u => u.CommitAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        // Act
        var command = new ReceiveContactCommand(customerId, channel, sourceMessageId, content);
        var result = await _useCase.ExecuteAsync(command, CancellationToken.None);

        // Assert
        result.Should().NotBeNull();
        result.Created.Should().BeFalse();
        result.ContactId.Should().Be(existingContact.Id);
        result.Status.Should().Be(ContactStatus.Received);

        _contactRepo.Verify(r => r.CreateAsync(It.IsAny<Contact>(), It.IsAny<CancellationToken>()), Times.Never);
        _handoffStore.Verify(h => h.CreatePendingAsync(It.IsAny<OutboundEvent>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_SameIdentityDifferentContent_ShouldThrowConflict()
    {
        // Arrange
        var customerId = "cust-123";
        var channel = "email";
        var sourceMessageId = "msg-001";

        var existingContact = TestDataBuilder.AContact()
            .WithCustomerId(customerId)
            .WithChannel(channel)
            .WithSourceMessageId(sourceMessageId)
            .WithContent("Original content")
            .Build();

        _contactRepo.Setup(r => r.FindByIdentityAsync(customerId, channel, sourceMessageId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingContact);

        _unitOfWork.Setup(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _unitOfWork.Setup(u => u.CommitAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        // Act
        var command = new ReceiveContactCommand(customerId, channel, sourceMessageId, "Different content");
        var act = async () => await _useCase.ExecuteAsync(command, CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<ConflictException>()
            .Where(e => e.Code == "source_message_conflict");
    }

    [Theory]
    [InlineData("", "channel_invalid")]
    [InlineData("   ", "channel_invalid")]
    [InlineData("this-channel-name-is-definitely-longer-than-fifty-characters", "channel_invalid")]
    public async Task ExecuteAsync_InvalidChannel_ShouldThrowValidation(string channel, string expectedCode)
    {
        // Arrange
        var command = new ReceiveContactCommand("cust-123", channel, "msg-001", "Test message");

        // Act
        var act = async () => await _useCase.ExecuteAsync(command, CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<DomainException>()
            .Where(e => e.Code == expectedCode);

        _contactRepo.Verify(r => r.FindByIdentityAsync(
            It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("", "source_message_id_invalid")]
    [InlineData("   ", "source_message_id_invalid")]
    public async Task ExecuteAsync_EmptySourceMessageId_ShouldThrowValidation(string sourceMessageId, string expectedCode)
    {
        // Arrange
        var command = new ReceiveContactCommand("cust-123", "email", sourceMessageId, "Test message");

        // Act
        var act = async () => await _useCase.ExecuteAsync(command, CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<DomainException>()
            .Where(e => e.Code == expectedCode);

        _contactRepo.Verify(r => r.FindByIdentityAsync(
            It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_SourceMessageIdLongerThan200_ShouldThrowValidation()
    {
        // Arrange
        var command = new ReceiveContactCommand("cust-123", "email", new string('m', 201), "Test message");

        // Act
        var act = async () => await _useCase.ExecuteAsync(command, CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<DomainException>()
            .Where(e => e.Code == "source_message_id_invalid");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\n\r")]
    public async Task ExecuteAsync_WhitespaceContent_ShouldThrowValidationEvenForExistingIdentity(string content)
    {
        // Arrange - identity already exists, but invalid input must still be rejected as 422.
        _contactRepo.Setup(r => r.FindByIdentityAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(TestDataBuilder.AContact().Build());

        var command = new ReceiveContactCommand("cust-123", "email", "msg-001", content);

        // Act
        var act = async () => await _useCase.ExecuteAsync(command, CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<DomainException>()
            .Where(e => e.Code == "content_invalid");

        _contactRepo.Verify(r => r.FindByIdentityAsync(
            It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_ContentLongerThan10000_ShouldThrowValidation()
    {
        // Arrange
        var command = new ReceiveContactCommand("cust-123", "email", "msg-001", new string('x', 10001));

        // Act
        var act = async () => await _useCase.ExecuteAsync(command, CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<DomainException>()
            .Where(e => e.Code == "content_invalid");
    }

    [Fact]
    public async Task ExecuteAsync_ValidBoundaryValues_ShouldCreate()
    {
        // Arrange
        var channel = new string('c', 50);
        var sourceMessageId = new string('s', 200);
        var content = new string('x', 10000);
        var now = DateTime.UtcNow;

        _clock.Setup(c => c.UtcNow).Returns(now);
        _contactRepo.Setup(r => r.FindByIdentityAsync("cust-123", channel, sourceMessageId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Contact?)null);

        var createdContact = TestDataBuilder.AContact()
            .WithChannel(channel)
            .WithSourceMessageId(sourceMessageId)
            .WithContent(content)
            .WithReceivedAt(now)
            .Build();

        _contactRepo.Setup(r => r.CreateAsync(It.IsAny<Contact>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CreateContactResult(createdContact, true));

        // Act
        var result = await _useCase.ExecuteAsync(
            new ReceiveContactCommand("cust-123", channel, sourceMessageId, content), CancellationToken.None);

        // Assert
        result.Created.Should().BeTrue();
        result.ContactId.Should().Be(createdContact.Id);
    }

    [Fact]
    public async Task ExecuteAsync_DuplicateWithSameOriginalContent_ShouldReturnCurrentState()
    {
        // Arrange - replay must return the existing protocol and its *current* state (200).
        var existingContact = TestDataBuilder.AContact()
            .WithContent("Test message")
            .WithStatus(ContactStatus.PendingReview)
            .Build();

        _contactRepo.Setup(r => r.FindByIdentityAsync(
                "cust-123", "email", "msg-001", It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingContact);

        // Act
        var result = await _useCase.ExecuteAsync(
            new ReceiveContactCommand("cust-123", "email", "msg-001", "Test message"), CancellationToken.None);

        // Assert
        result.Created.Should().BeFalse();
        result.ContactId.Should().Be(existingContact.Id);
        result.Status.Should().Be(ContactStatus.PendingReview);

        _unitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        _unitOfWork.Verify(u => u.CommitAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_ContentWithDifferentWhitespace_ShouldConflictBecauseHashUsesOriginal()
    {
        // Arrange - hashing is not normalized, so a trailing space is a different payload.
        var existingContact = TestDataBuilder.AContact()
            .WithContent("Test message")
            .Build();

        _contactRepo.Setup(r => r.FindByIdentityAsync(
                "cust-123", "email", "msg-001", It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingContact);

        // Act
        var act = async () => await _useCase.ExecuteAsync(
            new ReceiveContactCommand("cust-123", "email", "msg-001", "Test message "), CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<ConflictException>()
            .Where(e => e.Code == "source_message_conflict");
    }

    [Fact]
    public async Task ExecuteAsync_LostInsertRace_ShouldReturnWinnerWithoutCreatingAgain()
    {
        // Arrange
        var winner = TestDataBuilder.AContact()
            .WithContent("Test message")
            .Build();

        _contactRepo.SetupSequence(r => r.FindByIdentityAsync(
                "cust-123", "email", "msg-001", It.IsAny<CancellationToken>()))
            .ReturnsAsync((Contact?)null)
            .ReturnsAsync(winner);

        _contactRepo.Setup(r => r.CreateAsync(It.IsAny<Contact>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CreateContactResult(winner, false));

        // Act
        var result = await _useCase.ExecuteAsync(
            new ReceiveContactCommand("cust-123", "email", "msg-001", "Test message"), CancellationToken.None);

        // Assert
        result.Created.Should().BeFalse();
        result.ContactId.Should().Be(winner.Id);

        _unitOfWork.Verify(u => u.RollbackAsync(It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWork.Verify(u => u.CommitAsync(It.IsAny<CancellationToken>()), Times.Never);
        _handoffStore.Verify(h => h.CreatePendingAsync(It.IsAny<OutboundEvent>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_LostInsertRaceWithDifferentContent_ShouldConflict()
    {
        // Arrange
        var winner = TestDataBuilder.AContact()
            .WithContent("Winner content")
            .Build();

        _contactRepo.SetupSequence(r => r.FindByIdentityAsync(
                "cust-123", "email", "msg-001", It.IsAny<CancellationToken>()))
            .ReturnsAsync((Contact?)null)
            .ReturnsAsync(winner);

        _contactRepo.Setup(r => r.CreateAsync(It.IsAny<Contact>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CreateContactResult(winner, false));

        // Act
        var act = async () => await _useCase.ExecuteAsync(
            new ReceiveContactCommand("cust-123", "email", "msg-001", "Loser content"), CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<ConflictException>()
            .Where(e => e.Code == "source_message_conflict");

        _unitOfWork.Verify(u => u.RollbackAsync(It.IsAny<CancellationToken>()), Times.AtLeastOnce);
    }
}