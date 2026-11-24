using FluentAssertions;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Domain.Contacts;
using LozefMessageCatalogService.Core.Domain.Events;
using System.Text.Json;
using LozefMessageCatalogService.IntegrationTests.Fixtures;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LozefMessageCatalogService.IntegrationTests.Repositories;

[Collection("IntegrationTests")]
public class ContactRepositoryTests : IDisposable
{
    private readonly IServiceScope _scope;
    private readonly IContactRepository _repository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IEventHandoffStore _handoffs;

    public ContactRepositoryTests(IntegrationTestFixture fixture)
    {
        _scope = fixture.CreateScope();
        var sp = _scope.ServiceProvider;
        _repository = sp.GetRequiredService<IContactRepository>();
        _unitOfWork = sp.GetRequiredService<IUnitOfWork>();
        _handoffs = sp.GetRequiredService<IEventHandoffStore>();
    }

    public void Dispose() => _scope.Dispose();

    [Fact]
    public async Task CreateAsync_NewContact_ShouldPersistAndReturnCreated()
    {
        // Arrange
        var contact = Contact.Create(
            Guid.NewGuid(), "cust-1", "email", "msg-1", "Test content",
            DateTime.UtcNow);

        // Act
        var result = await _repository.CreateAsync(contact, CancellationToken.None);

        // Assert
        result.Should().NotBeNull();
        result.Created.Should().BeTrue();
        result.Contact.Should().BeEquivalentTo(contact, opts => opts.Excluding(c => c.Version));
    }

    [Fact]
    public async Task CreateAsync_DuplicateContact_ShouldReturnExisting()
    {
        // Arrange
        var contact = Contact.Create(
            Guid.NewGuid(), "cust-2", "email", "msg-2", "Test content",
            DateTime.UtcNow);

        await _repository.CreateAsync(contact, CancellationToken.None);
        await _unitOfWork.CommitAsync(CancellationToken.None);

        // Act - try to create with same identity
        var duplicate = Contact.Create(
            Guid.NewGuid(), "cust-2", "email", "msg-2", "Test content",
            DateTime.UtcNow);

        var result = await _repository.CreateAsync(duplicate, CancellationToken.None);

        // Assert
        result.Created.Should().BeFalse();
        result.Contact.Id.Should().Be(contact.Id);
    }

    [Fact]
    public async Task GetByIdAsync_ExistingContact_ShouldReturnContact()
    {
        // Arrange
        var contact = Contact.Create(
            Guid.NewGuid(), "cust-3", "email", "msg-3", "Test content",
            DateTime.UtcNow);

        await _repository.CreateAsync(contact, CancellationToken.None);
        await _unitOfWork.CommitAsync(CancellationToken.None);

        // Act
        var found = await _repository.GetByIdAsync(contact.Id, CancellationToken.None);

        // Assert
        found.Should().NotBeNull();
        found!.Id.Should().Be(contact.Id);
        found.CustomerId.Should().Be("cust-3");
    }

    [Fact]
    public async Task GetByIdAsync_NonExistentContact_ShouldReturnNull()
    {
        // Act
        var found = await _repository.GetByIdAsync(Guid.NewGuid(), CancellationToken.None);

        // Assert
        found.Should().BeNull();
    }

    [Fact]
    public async Task FindByIdentityAsync_ExistingIdentity_ShouldReturnContact()
    {
        // Arrange
        var contact = Contact.Create(
            Guid.NewGuid(), "cust-4", "sms", "msg-4", "Test content",
            DateTime.UtcNow);

        await _repository.CreateAsync(contact, CancellationToken.None);
        await _unitOfWork.CommitAsync(CancellationToken.None);

        // Act
        var found = await _repository.FindByIdentityAsync("cust-4", "sms", "msg-4", CancellationToken.None);

        // Assert
        found.Should().NotBeNull();
        found!.Id.Should().Be(contact.Id);
    }

    [Fact]
    public async Task TryUpdateAsync_ExistingContact_ShouldPersistChanges()
    {
        // Arrange
        var contact = Contact.Create(
            Guid.NewGuid(), "cust-5", "email", "msg-5", "Original content",
            DateTime.UtcNow);

        await _repository.CreateAsync(contact, CancellationToken.None);
        await _unitOfWork.CommitAsync(CancellationToken.None);

        // Act
        contact.MarkAnalyzing();
        var updated = await _repository.TryUpdateAsync(contact, contact.Version - 1, CancellationToken.None);
        await _unitOfWork.CommitAsync(CancellationToken.None);

        // Assert
        updated.Should().BeTrue();

        var found = await _repository.GetByIdAsync(contact.Id, CancellationToken.None);
        found!.Status.Should().Be(ContactStatus.Analyzing);
        found.Version.Should().Be(2);
    }

    [Fact]
    public async Task NextSequenceAsync_ShouldReturnIncrementingSequences()
    {
        // Arrange
        var contact = Contact.Create(
            Guid.NewGuid(), "cust-6", "email", "msg-6", "Test content",
            DateTime.UtcNow);

        await _repository.CreateAsync(contact, CancellationToken.None);
        await _unitOfWork.CommitAsync(CancellationToken.None);

        // Act & Assert - first call returns 1 (no events yet)
        var seq1 = await _repository.NextSequenceAsync(contact.Id, CancellationToken.None);
        seq1.Should().Be(1);

        // Create an event with sequence 1
        var evt1 = new OutboundEvent(
            EventId: Guid.NewGuid(),
            ContactId: contact.Id,
            Sequence: seq1,
            EventType: CatalogEventTypes.ContactReceived,
            SchemaVersion: CatalogEvent.CurrentSchemaVersion,
            OccurredAt: DateTime.UtcNow,
            CorrelationId: contact.Id,
            CausationId: null,
            Payload: JsonSerializer.SerializeToElement(new { channel = "email" }),
            PayloadHash: "hash1");
        await _handoffs.CreatePendingAsync(evt1, CancellationToken.None);
        await _unitOfWork.CommitAsync(CancellationToken.None);

        // Second call returns 2 (one event exists)
        var seq2 = await _repository.NextSequenceAsync(contact.Id, CancellationToken.None);
        seq2.Should().Be(2);

        // Create another event with sequence 2
        var evt2 = new OutboundEvent(
            EventId: Guid.NewGuid(),
            ContactId: contact.Id,
            Sequence: seq2,
            EventType: CatalogEventTypes.ContactReceived,
            SchemaVersion: CatalogEvent.CurrentSchemaVersion,
            OccurredAt: DateTime.UtcNow,
            CorrelationId: contact.Id,
            CausationId: null,
            Payload: JsonSerializer.SerializeToElement(new { channel = "email" }),
            PayloadHash: "hash2");
        await _handoffs.CreatePendingAsync(evt2, CancellationToken.None);
        await _unitOfWork.CommitAsync(CancellationToken.None);

        // Third call returns 3 (two events exist)
        var seq3 = await _repository.NextSequenceAsync(contact.Id, CancellationToken.None);
        seq3.Should().Be(3);
    }
}