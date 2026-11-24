using FluentAssertions;
using LozefMessageCatalogService.Core.Application.Errors;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Application.UseCases;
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
    private readonly Mock<IUnitOfWork> _unitOfWork;
    private readonly Mock<IClock> _clock;
    private readonly ReceiveContact _useCase;

    public ReceiveContactTests()
    {
        _contactRepo = new Mock<IContactRepository>();
        _handoffStore = new Mock<IEventHandoffStore>();
        _unitOfWork = new Mock<IUnitOfWork>();
        _clock = new Mock<IClock>();

        _clock.Setup(c => c.UtcNow).Returns(DateTime.UtcNow);

        _useCase = new ReceiveContact(
            _contactRepo.Object,
            _handoffStore.Object,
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
}