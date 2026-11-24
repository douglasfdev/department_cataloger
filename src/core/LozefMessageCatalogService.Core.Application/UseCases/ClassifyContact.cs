using System.Text.Json;
using LozefMessageCatalogService.Core.Application.Errors;
using LozefMessageCatalogService.Core.Application.Policies;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Domain.Contacts;
using LozefMessageCatalogService.Core.Domain.Departments;
using LozefMessageCatalogService.Core.Domain.Events;

namespace LozefMessageCatalogService.Core.Application.UseCases;

public sealed class ClassifyContact(
    IContactRepository contacts,
    IDepartmentRepository departments,
    IDispatchRepository dispatches,
    IProcessingOperationRepository operations,
    IEventHandoffStore handoffs,
    IMessageClassifier classifier,
    IClassificationPolicy classificationPolicy,
    IUnitOfWork unitOfWork,
    IClock clock)
{
    public async Task ExecuteAsync(Guid contactId, int generation, string leaseOwner, long fencingToken, ulong operationVersion, CancellationToken ct)
    {
        var contact = await contacts.GetByIdAsync(contactId, ct)
            ?? throw new NotFoundException($"Contact {contactId} not found.");

        var operation = await operations.GetByGenerationAsync(contactId, ProcessingStage.Classify, generation, ct)
            ?? throw new PreconditionFailedException("Classification operation not found.");

        // Replays of an already completed operation are idempotent: never reclassify or re-emit.
        if (operation.Status == ProcessingStatus.Completed)
            return;

        EnsureLease(operation, leaseOwner, fencingToken, operationVersion);

        // The contact version observed before the AI call is the optimistic precondition for the
        // result write. A concurrent change makes this attempt lose instead of overwriting.
        var expectedContactVersion = contact.Version;

        var enabledCategories = await departments.GetEnabledCategoriesAsync(ct);
        var categoryCodes = enabledCategories.Select(c => c.Code).ToArray();

        // The AI call happens outside any database transaction so a slow provider never holds
        // locks. The persisted lease bounds the work and the fencing token guards the commit.
        var result = await classifier.ClassifyAsync(contact, categoryCodes, ct);

        Category? category = null;
        Department? department = null;
        if (!result.NeedsReview && result.CategoryCode is not null)
        {
            category = enabledCategories.FirstOrDefault(c => string.Equals(c.Code, result.CategoryCode, StringComparison.OrdinalIgnoreCase));
            if (category is not null)
                department = await departments.GetByIdAsync(category.DepartmentId, ct);
        }

        var autoRoute = classificationPolicy.ShouldRouteAutomatically(
            result, result.CategoryCode, category?.Enabled ?? false, department?.Active ?? false);

        var now = clock.UtcNow;

        await unitOfWork.BeginTransactionAsync(ct);
        try
        {
            // Allocate the first sequence and reserve the next one for the paired event. Both are
            // written in this transaction, and the contact version guard prevents two concurrent
            // classifiers from claiming the same block.
            var seqBase = await contacts.NextSequenceAsync(contact.Id, ct);

            if (autoRoute && category is not null && department is not null)
            {
                contact.ApplyClassification(
                    category.Code,
                    result.Priority!.Value,
                    result.Subject!,
                    "automatic",
                    department.Id,
                    now,
                    catalogVersion: result.CatalogVersion,
                    problemId: result.ProblemId);

                if (!await contacts.TryUpdateAsync(contact, expectedContactVersion, ct))
                    throw new PreconditionFailedException($"Contact {contactId} changed while it was being classified.");

                var dispatch = Dispatch.Create(Guid.NewGuid(), contact.Id, department.Id, contact.Version);
                await dispatches.AddAsync(dispatch, ct);

                await handoffs.CreatePendingAsync(BuildEvent(
                    contact.Id, seqBase, CatalogEventTypes.ClassificationOccurred, now,
                    new { categoryCode = category.Code, priority = result.Priority!.Value.ToString(), subject = contact.Subject }), ct);

                await handoffs.CreatePendingAsync(BuildEvent(
                    contact.Id, seqBase + 1, CatalogEventTypes.DispatchRequested, now,
                    new { dispatchId = dispatch.Id, departmentId = department.Id, categoryCode = category.Code }), ct);
            }
            else
            {
                contact.MoveToPendingReview();

                if (!await contacts.TryUpdateAsync(contact, expectedContactVersion, ct))
                    throw new PreconditionFailedException($"Contact {contactId} changed while it was being classified.");

                await handoffs.CreatePendingAsync(BuildEvent(
                    contact.Id, seqBase, CatalogEventTypes.ManualReviewRequested, now,
                    new { reason = result.ReviewReason ?? "classification_inconclusive" }), ct);
            }

            operation.Complete(leaseOwner, fencingToken, operationVersion);

            if (!await operations.TryUpdateAsync(operation, operationVersion, ct))
                throw new PreconditionFailedException($"Operation {operation.Id} changed while it was being completed.");

            await unitOfWork.CommitAsync(ct);
        }
        catch
        {
            await unitOfWork.RollbackAsync(ct);
            throw;
        }
    }

    /// <summary>
    /// Rejects stale workers before they spend an AI call: the lease owner, fencing token and
    /// version presented by the scheduler must match the persisted operation.
    /// </summary>
    private static void EnsureLease(
        ProcessingOperation operation,
        string leaseOwner,
        long fencingToken,
        ulong operationVersion)
    {
        if (operation.Status != ProcessingStatus.Running)
            throw new PreconditionFailedException($"Operation {operation.Id} is not running.");

        if (!string.Equals(operation.LeaseOwner, leaseOwner, StringComparison.Ordinal))
            throw new PreconditionFailedException($"Operation {operation.Id} lease is owned by another worker.");

        if (operation.FencingToken != fencingToken)
            throw new PreconditionFailedException($"Operation {operation.Id} fencing token is stale.");

        if (operation.Version != operationVersion)
            throw new PreconditionFailedException($"Operation {operation.Id} version is stale.");
    }

    private static OutboundEvent BuildEvent(Guid contactId, ulong sequence, string type, DateTime now, object payload) =>
        new(
            EventId: Guid.NewGuid(),
            ContactId: contactId,
            Sequence: sequence,
            EventType: type,
            SchemaVersion: CatalogEvent.CurrentSchemaVersion,
            OccurredAt: now,
            CorrelationId: contactId,
            CausationId: null,
            Payload: JsonSerializer.SerializeToElement(payload),
            PayloadHash: string.Empty);
}
