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
        var now = clock.UtcNow;
        var contact = await contacts.GetByIdAsync(contactId, ct)
            ?? throw new NotFoundException($"Contact {contactId} not found.");

        var enabledCategories = await departments.GetEnabledCategoriesAsync(ct);
        var categoryCodes = enabledCategories.Select(c => c.Code).ToArray();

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

        var operation = await operations.GetByGenerationAsync(contactId, ProcessingStage.Classify, generation, ct)
            ?? throw new PreconditionFailedException("Classification operation not found.");

        var expectedContactVersion = contact.Version;

        await unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var seqBase = await contacts.NextSequenceAsync(contact.Id, ct);

            if (autoRoute && category is not null && department is not null)
            {
                contact.ApplyClassification(
                    category.Code,
                    result.Priority!.Value,
                    result.Subject!,
                    "automatic",
                    department.Id,
                    now);

                await contacts.TryUpdateAsync(contact, expectedContactVersion, ct);

                var dispatch = Dispatch.Create(Guid.NewGuid(), contact.Id, department.Id, contact.Version);
                await dispatches.AddAsync(dispatch, ct);

                await handoffs.CreatePendingAsync(BuildEvent(
                    contact.Id, seqBase, CatalogEventTypes.ClassificationOccurred, now,
                    new { categoryCode = category.Code, priority = result.Priority!.Value.ToString(), subject = result.Subject }), ct);

                await handoffs.CreatePendingAsync(BuildEvent(
                    contact.Id, seqBase + 1, CatalogEventTypes.DispatchRequested, now,
                    new { dispatchId = dispatch.Id, departmentId = department.Id, categoryCode = category.Code }), ct);

                operation.Complete(leaseOwner, fencingToken, operationVersion);
            }
            else
            {
                contact.MoveToPendingReview();
                await contacts.TryUpdateAsync(contact, expectedContactVersion, ct);

                await handoffs.CreatePendingAsync(BuildEvent(
                    contact.Id, seqBase, CatalogEventTypes.ManualReviewRequested, now,
                    new { reason = result.ReviewReason ?? "classification_inconclusive" }), ct);

                operation.Complete(leaseOwner, fencingToken, operationVersion);
            }

            await operations.TryUpdateAsync(operation, operationVersion, ct);
            await unitOfWork.CommitAsync(ct);
        }
        catch
        {
            await unitOfWork.RollbackAsync(ct);
            throw;
        }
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