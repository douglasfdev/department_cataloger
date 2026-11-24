using System.Text.Json;
using LozefMessageCatalogService.Core.Application.Errors;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Domain.Contacts;
using LozefMessageCatalogService.Core.Domain.Events;

namespace LozefMessageCatalogService.Core.Application.UseCases;

public sealed record ReceiveContactCommand(
    string CustomerId,
    string Channel,
    string SourceMessageId,
    string Content);

public sealed record ReceiveContactResult(
    Guid ContactId,
    ContactStatus Status,
    DateTime ReceivedAt,
    bool Created);

public sealed class ReceiveContact(
    IContactRepository contacts,
    IEventHandoffStore handoffs,
    IUnitOfWork unitOfWork,
    IClock clock)
{
    public async Task<ReceiveContactResult> ExecuteAsync(ReceiveContactCommand command, CancellationToken ct)
    {
        var existing = await contacts.FindByIdentityAsync(
            command.CustomerId, command.Channel, command.SourceMessageId, ct);

        if (existing is not null)
        {
            if (!string.Equals(existing.ContentHash, Contact.ComputeHash(command.Content), StringComparison.Ordinal))
                throw new ConflictException("source_message_conflict",
                    "A different message already exists for this (customer, channel, sourceMessageId).");

            return new ReceiveContactResult(existing.Id, existing.Status, existing.ReceivedAt, Created: false);
        }

        var now = clock.UtcNow;
        var contact = Contact.Create(
            Guid.NewGuid(), command.CustomerId, command.Channel, command.SourceMessageId, command.Content, now);

        await unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var created = await contacts.CreateAsync(contact, ct);
            if (!created.Created)
            {
                // Lost race: re-read the winner.
                await unitOfWork.RollbackAsync(ct);
                var winner = await contacts.FindByIdentityAsync(
                    command.CustomerId, command.Channel, command.SourceMessageId, ct)
                    ?? throw new ConflictException("source_message_conflict", "Concurrent insert conflict.");

                if (!string.Equals(winner.ContentHash, contact.ContentHash, StringComparison.Ordinal))
                    throw new ConflictException("source_message_conflict",
                        "A different message already exists for this key.");

                return new ReceiveContactResult(winner.Id, winner.Status, winner.ReceivedAt, Created: false);
            }

            var sequence = await contacts.NextSequenceAsync(created.Contact.Id, ct);
            var evt = new OutboundEvent(
                EventId: Guid.NewGuid(),
                ContactId: created.Contact.Id,
                Sequence: sequence,
                EventType: CatalogEventTypes.ContactReceived,
                SchemaVersion: CatalogEvent.CurrentSchemaVersion,
                OccurredAt: now,
                CorrelationId: created.Contact.Id,
                CausationId: null,
                Payload: JsonSerializer.SerializeToElement(new
                {
                    channel = created.Contact.Channel,
                    sourceMessageId = created.Contact.SourceMessageId,
                    receivedAt = created.Contact.ReceivedAt
                }),
                PayloadHash: string.Empty);

            await handoffs.CreatePendingAsync(evt, ct);
            await unitOfWork.CommitAsync(ct);

            return new ReceiveContactResult(created.Contact.Id, created.Contact.Status, created.Contact.ReceivedAt, Created: true);
        }
        catch
        {
            await unitOfWork.RollbackAsync(ct);
            throw;
        }
    }
}

