using System.Diagnostics;
using System.Text.Json;
using LozefMessageCatalogService.Core.Application.Common;
using LozefMessageCatalogService.Core.Application.Errors;
using LozefMessageCatalogService.Core.Application.Policies;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Application.Telemetry;
using LozefMessageCatalogService.Core.Domain.Common;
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
    IProcessingOperationRepository operations,
    IOperationalOccurrenceStore occurrences,
    IUnitOfWork unitOfWork,
    IClock clock)
{
    public async Task<ReceiveContactResult> ExecuteAsync(ReceiveContactCommand command, CancellationToken ct)
    {
        using var receiveSpan = ActivitySources.Instance.StartActivity("receive_contact", ActivityKind.Internal);
        
        // Validate the incoming message before looking at identity so an invalid payload never
        // masquerades as a duplicate (200) or a hash conflict (409).
        Validate(command);

        var existing = await contacts.FindByIdentityAsync(
            command.CustomerId, command.Channel, command.SourceMessageId, ct);

        if (existing is not null)
        {
            if (receiveSpan?.IsAllDataRequested == true)
            {
                receiveSpan.SetTag("contact.id", existing.Id.ToString());
                receiveSpan.SetTag("contact.duplicate", true);
            }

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

                if (receiveSpan?.IsAllDataRequested == true)
                {
                    receiveSpan.SetTag("contact.id", winner.Id.ToString());
                    receiveSpan.SetTag("contact.duplicate", true);
                }

                return new ReceiveContactResult(winner.Id, winner.Status, winner.ReceivedAt, Created: false);
            }

            if (receiveSpan?.IsAllDataRequested == true)
            {
                receiveSpan.SetTag("contact.id", created.Contact.Id.ToString());
                receiveSpan.SetTag("contact.created", true);
            }

            Meters.ContactsReceived.Add(1);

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
                    contactId = created.Contact.Id,
                    channel = created.Contact.Channel,
                    sourceMessageId = created.Contact.SourceMessageId,
                    receivedAt = created.Contact.ReceivedAt
                }),
                PayloadHash: string.Empty);

            await handoffs.CreatePendingAsync(evt, ct);

            // Pipeline repair: create the initial classification operation so the durable scheduler
            // can claim and process this contact, and record the receive timeline occurrences.
            var operation = ProcessingOperation.Create(
                Guid.NewGuid(), created.Contact.Id, ProcessingStage.Classify, generation: 1,
                OperationalPolicy.Default.Version, now);
            await operations.AddAsync(operation, ct);

            if (receiveSpan?.IsAllDataRequested == true)
            {
                receiveSpan.SetTag("operation.id", operation.Id.ToString());
            }

            await occurrences.AppendAsync(
                created.Contact.Id, OperationalStage.Receive, OperationalKind.ReceiveStarted,
                now, operation.Id, ct: ct);

            await occurrences.AppendAsync(
                created.Contact.Id, OperationalStage.Receive, OperationalKind.ReceiveCompleted,
                now, operation.Id, durationSeconds: 0, ct: ct);

            await unitOfWork.CommitAsync(ct);

            return new ReceiveContactResult(created.Contact.Id, created.Contact.Status, created.Contact.ReceivedAt, Created: true);
        }
        catch
        {
            await unitOfWork.RollbackAsync(ct);
            throw;
        }
    }

    /// <summary>
    /// Enforces the receive contract: channel 1-50, sourceMessageId 1-200 and content 1-10.000
    /// non-whitespace characters. Codes match the domain invariants so the HTTP boundary maps
    /// them to 422 regardless of whether the message is new or a replay.
    /// </summary>
    private static void Validate(ReceiveContactCommand command)
    {
        if (!Text.IsValid(command.Channel, 1, 50))
            throw new DomainException("channel_invalid", "Channel must be 1-50 characters.");

        if (!Text.IsValid(command.SourceMessageId, 1, 200))
            throw new DomainException("source_message_id_invalid", "SourceMessageId must be 1-200 characters.");

        if (!Text.IsValid(command.Content, 1, 10000))
            throw new DomainException("content_invalid", "Content must be 1-10.000 characters and not only whitespace.");
    }
}

