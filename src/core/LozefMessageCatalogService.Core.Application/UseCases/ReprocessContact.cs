using System.Diagnostics;
using System.Text.Json;
using LozefMessageCatalogService.Core.Application.Errors;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Application.Telemetry;
using LozefMessageCatalogService.Core.Domain.Classification;
using LozefMessageCatalogService.Core.Domain.Contacts;
using LozefMessageCatalogService.Core.Domain.Events;

namespace LozefMessageCatalogService.Core.Application.UseCases;

public sealed record ReprocessContactCommand(
    Guid ContactId,
    Guid OperationId,
    ulong ExpectedVersion,
    string Justification,
    string ActorId);

public sealed record ReprocessContactResult(Guid ContactId, Guid OperationId, ContactStatus Status, bool AlreadyApplied);

public sealed class ReprocessContact(
    IContactRepository contacts,
    IRecoveryRepository recoveries,
    IProcessingOperationRepository operations,
    IEventHandoffStore handoffs,
    IUnitOfWork unitOfWork,
    IClock clock)
{
    public async Task<ReprocessContactResult> ExecuteAsync(ReprocessContactCommand command, CancellationToken ct)
    {
        using var reprocessSpan = ActivitySources.Instance.StartActivity("reprocess_contact", ActivityKind.Internal);

        var existing = await recoveries.GetByOperationIdAsync(command.OperationId, ct);
        if (existing is not null)
        {
            var contact = await contacts.GetByIdAsync(existing.ContactId, ct)
                ?? throw new NotFoundException("Contact not found.");

            if (reprocessSpan?.IsAllDataRequested == true)
            {
                reprocessSpan.SetTag("contact.id", contact.Id.ToString());
                reprocessSpan.SetTag("operation.idempotent_replay", true);
            }

            return new ReprocessContactResult(contact.Id, existing.OperationId, contact.Status, AlreadyApplied: true);
        }

        var target = await contacts.GetByIdAsync(command.ContactId, ct)
            ?? throw new NotFoundException("Contact not found.");

        if (reprocessSpan?.IsAllDataRequested == true)
        {
            reprocessSpan.SetTag("contact.id", command.ContactId.ToString());
            reprocessSpan.SetTag("operation.id", command.OperationId.ToString());
            reprocessSpan.SetTag("contact.status", target.Status.ToString());
        }

        if (target.Status == ContactStatus.Forwarded)
            throw new ConflictException("already_forwarded", "Forwarded contacts cannot be reprocessed.");
        if (target.Status != ContactStatus.Failed)
            throw new ConflictException("not_failed", "Only failed contacts can be reprocessed.");

        if (target.Version != command.ExpectedVersion)
            throw new PreconditionFailedException("Contact version does not match If-Match.");

        var stage = target.CategoryCode is null ? ProcessingStage.Classify : ProcessingStage.Dispatch;

        var active = await operations.GetActiveAsync(target.Id, stage, ct);
        if (active is not null && active.Status is ProcessingStatus.Pending or ProcessingStatus.Running)
            throw new ConflictException("operation_active", "An operation is already active for this contact.");

        var now = clock.UtcNow;

        await unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var expectedVersion = target.Version;
            target.RecoverForReprocess();
            await contacts.TryUpdateAsync(target, expectedVersion, ct);

            var generation = (active?.Generation ?? 0) + 1;
            var operation = ProcessingOperation.Create(
                Guid.NewGuid(), target.Id, stage, generation, "1", now);
            await operations.AddAsync(operation, ct);

            if (reprocessSpan?.IsAllDataRequested == true)
            {
                reprocessSpan.SetTag("operation.new_id", operation.Id.ToString());
                reprocessSpan.SetTag("operation.generation", generation);
                reprocessSpan.SetTag("operation.stage", stage.ToString());
            }

            var recovery = RecoveryRequest.Create(
                command.OperationId, target.Id, command.ActorId, command.Justification,
                expectedVersion, generation, now);
            await recoveries.AddAsync(recovery, ct);

            var seq = await contacts.NextSequenceAsync(target.Id, ct);
            var evt = new OutboundEvent(
                Guid.NewGuid(), target.Id, seq, CatalogEventTypes.ManualReviewRequested,
                CatalogEvent.CurrentSchemaVersion, now, target.Id, null,
                JsonSerializer.SerializeToElement(new { contactId = target.Id, reason = "reprocess", stage = stage.ToString() }),
                string.Empty);
            await handoffs.CreatePendingAsync(evt, ct);

            await unitOfWork.CommitAsync(ct);
            return new ReprocessContactResult(target.Id, command.OperationId, target.Status, AlreadyApplied: false);
        }
        catch
        {
            await unitOfWork.RollbackAsync(ct);
            throw;
        }
    }
}