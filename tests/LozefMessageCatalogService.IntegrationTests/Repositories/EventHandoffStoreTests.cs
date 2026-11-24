using FluentAssertions;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Domain.Events;
using System.Text.Json;
using LozefMessageCatalogService.IntegrationTests.Fixtures;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LozefMessageCatalogService.IntegrationTests.Repositories;

[Collection("IntegrationTests")]
public class EventHandoffStoreTests
{
    private readonly IEventHandoffStore _store;
    private readonly IUnitOfWork _unitOfWork;

    public EventHandoffStoreTests(IntegrationTestFixture fixture)
    {
        _store = fixture.ServiceProvider.GetRequiredService<IEventHandoffStore>();
        _unitOfWork = fixture.ServiceProvider.GetRequiredService<IUnitOfWork>();
    }

    [Fact]
    public async Task CreatePendingAsync_NewEvent_ShouldReturnEventId()
    {
        // Arrange
        var contactId = Guid.NewGuid();
        var evt = new OutboundEvent(
            EventId: Guid.NewGuid(),
            ContactId: contactId,
            Sequence: 1,
            EventType: CatalogEventTypes.ContactReceived,
            SchemaVersion: CatalogEvent.CurrentSchemaVersion,
            OccurredAt: DateTime.UtcNow,
            CorrelationId: contactId,
            CausationId: null,
            Payload: JsonSerializer.SerializeToElement(new { channel = "email" }),
            PayloadHash: "hash123");

        // Act
        var eventId = await _store.CreatePendingAsync(evt, CancellationToken.None);
        await _unitOfWork.CommitAsync(CancellationToken.None);

        // Assert
        eventId.Should().NotBeNull();
        eventId.Should().Be(evt.EventId);
    }

    [Fact]
    public async Task ClaimBatchAsync_PendingEvents_ShouldReturnEvents()
    {
        // Arrange
        var contactId = Guid.NewGuid();
        var evt = new OutboundEvent(
            EventId: Guid.NewGuid(),
            ContactId: contactId,
            Sequence: 1,
            EventType: CatalogEventTypes.ContactReceived,
            SchemaVersion: CatalogEvent.CurrentSchemaVersion,
            OccurredAt: DateTime.UtcNow,
            CorrelationId: contactId,
            CausationId: null,
            Payload: JsonSerializer.SerializeToElement(new { channel = "email" }),
            PayloadHash: "hash456");

        await _store.CreatePendingAsync(evt, CancellationToken.None);
        await _unitOfWork.CommitAsync(CancellationToken.None);

        // Act
        var claimed = await _store.ClaimBatchAsync(10, "test-worker", TimeSpan.FromMinutes(5), CancellationToken.None);

        // Assert
        claimed.Should().ContainSingle(e => e.EventId == evt.EventId);
        claimed.First().Attempts.Should().Be(1);
    }

    [Fact]
    public async Task MarkTransferredAsync_ClaimedEvent_ShouldMarkAsTransferred()
    {
        // Arrange
        var contactId = Guid.NewGuid();
        var evt = new OutboundEvent(
            EventId: Guid.NewGuid(),
            ContactId: contactId,
            Sequence: 1,
            EventType: CatalogEventTypes.ContactReceived,
            SchemaVersion: CatalogEvent.CurrentSchemaVersion,
            OccurredAt: DateTime.UtcNow,
            CorrelationId: contactId,
            CausationId: null,
            Payload: JsonSerializer.SerializeToElement(new { channel = "email" }),
            PayloadHash: "hash789");

        await _store.CreatePendingAsync(evt, CancellationToken.None);
        await _unitOfWork.CommitAsync(CancellationToken.None);

        var claimed = await _store.ClaimBatchAsync(10, "test-worker", TimeSpan.FromMinutes(5), CancellationToken.None);
        var claimedEvent = claimed.First();

        // Act
        await _store.MarkTransferredAsync(claimedEvent.EventId, "test-worker", CancellationToken.None);
        await _unitOfWork.CommitAsync(CancellationToken.None);

        // Assert - event should no longer be claimable
        var claimedAgain = await _store.ClaimBatchAsync(10, "test-worker", TimeSpan.FromMinutes(5), CancellationToken.None);
        claimedAgain.Should().BeEmpty();
    }

    [Fact]
    public async Task RescheduleAsync_ClaimedEvent_ShouldReschedule()
    {
        // Arrange
        var contactId = Guid.NewGuid();
        var evt = new OutboundEvent(
            EventId: Guid.NewGuid(),
            ContactId: contactId,
            Sequence: 1,
            EventType: CatalogEventTypes.ContactReceived,
            SchemaVersion: CatalogEvent.CurrentSchemaVersion,
            OccurredAt: DateTime.UtcNow,
            CorrelationId: contactId,
            CausationId: null,
            Payload: JsonSerializer.SerializeToElement(new { channel = "email" }),
            PayloadHash: "hash999");

        await _store.CreatePendingAsync(evt, CancellationToken.None);
        await _unitOfWork.CommitAsync(CancellationToken.None);

        var claimed = await _store.ClaimBatchAsync(10, "test-worker", TimeSpan.FromMinutes(5), CancellationToken.None);
        var claimedEvent = claimed.First();
        var nextAttempt = DateTime.UtcNow.AddMinutes(10);

        // Act
        await _store.RescheduleAsync(claimedEvent.EventId, "test-worker", nextAttempt, 2, CancellationToken.None);
        await _unitOfWork.CommitAsync(CancellationToken.None);

        // Assert - should be claimable after reschedule time (but not immediately)
        var claimedAgain = await _store.ClaimBatchAsync(10, "test-worker", TimeSpan.FromMinutes(5), CancellationToken.None);
        // Should not be claimable yet since nextAttempt is in the future
        claimedAgain.Should().BeEmpty();
    }
}