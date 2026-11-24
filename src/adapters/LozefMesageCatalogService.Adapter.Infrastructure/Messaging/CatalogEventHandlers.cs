using System.Text.Json;
using LozefMessageCatalogService.Core.Application.Policies;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Application.UseCases;
using LozefMessageCatalogService.Core.Domain.Contacts;
using LozefMessageCatalogService.Core.Domain.Departments;
using LozefMessageCatalogService.Core.Domain.Events;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LozefMesageCatalogService.Adapter.Infrastructure.Messaging;

/// <summary>
/// Handles business logic for catalog integration events.
/// Each handler validates the event, revalidates contact/catalog state, and applies effects atomically.
/// </summary>
public sealed class CatalogEventHandlers(
    IServiceScopeFactory scopeFactory,
    ILogger<CatalogEventHandlers> logger)
{
    private static readonly HashSet<string> HandledEventTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        CatalogEventTypes.ContactReceived,
        CatalogEventTypes.ClassificationOccurred,
        CatalogEventTypes.DispatchRequested,
        CatalogEventTypes.DispatchConfirmed,
        CatalogEventTypes.ProcessingFailed,
        CatalogEventTypes.ManualReviewRequested,
        CatalogEventTypes.ManualReviewCompleted
    };

    public async Task HandleAsync(EventDocumentReference reference, CancellationToken ct = default)
    {
        if (!HandledEventTypes.Contains(reference.EventType))
        {
            logger.LogDebug("Event type {EventType} not handled by CatalogEventHandlers", reference.EventType);
            return;
        }

        logger.LogInformation("Processing {EventType} event {EventId} for contact {ContactId}",
            reference.EventType, reference.EventId, reference.CorrelationId);

        using var scope = scopeFactory.CreateScope();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var contactRepo = scope.ServiceProvider.GetRequiredService<IContactRepository>();
        var catalogSnapshot = scope.ServiceProvider.GetRequiredService<ICatalogSnapshotPort>();
        var reviewPolicy = scope.ServiceProvider.GetRequiredService<HumanReviewPolicy>();
        var dispatchRepo = scope.ServiceProvider.GetRequiredService<IDispatchRepository>();
        var deptInbox = scope.ServiceProvider.GetRequiredService<IDepartmentInbox>();
        var consumerReceipts = scope.ServiceProvider.GetRequiredService<IConsumerReceiptRepository>();

        await unitOfWork.BeginTransactionAsync(ct);
        try
        {
            // Retrieve the full document from MongoDB
            var documentStore = scope.ServiceProvider.GetRequiredService<IEventDocumentStore>();
            var document = await documentStore.GetAsync<JsonElement>("catalog_events", reference.EventId, ct);
            if (document is null)
            {
                logger.LogWarning("Document not found for event {EventId}", reference.EventId);
                throw new InvalidOperationException($"Document not found: {reference.EventId}");
            }

            var payload = document.Payload;
            var contactId = payload.TryGetProperty("contactId", out var cidProp) && cidProp.TryGetGuid(out var cid)
                ? cid
                : reference.CorrelationId;

            // Revalidate contact exists and version
            var contact = await contactRepo.GetByIdAsync(contactId, ct);
            if (contact is null)
            {
                logger.LogWarning("Contact {ContactId} not found for event {EventId}", contactId, reference.EventId);
                throw new InvalidOperationException($"Contact not found: {contactId}");
            }

            // Dispatch to specific handler
            await DispatchAsync(reference.EventType, payload, contact, catalogSnapshot, reviewPolicy,
                dispatchRepo, deptInbox, ct);

            // Record consumer receipt
            await consumerReceipts.RecordAsync("catalog-handler", reference.EventId, contactId, ct);

            await unitOfWork.CommitAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            await unitOfWork.RollbackAsync(ct);
            logger.LogError(ex, "Failed to handle {EventType} event {EventId}", reference.EventType, reference.EventId);
            throw;
        }
    }

    private async Task DispatchAsync(
        string eventType,
        JsonElement payload,
        Contact contact,
        ICatalogSnapshotPort catalogSnapshot,
        HumanReviewPolicy reviewPolicy,
        IDispatchRepository dispatchRepo,
        IDepartmentInbox deptInbox,
        CancellationToken ct)
    {
        switch (eventType)
        {
            case CatalogEventTypes.ContactReceived:
                await HandleContactReceivedAsync(payload, contact, ct);
                break;

            case CatalogEventTypes.ClassificationOccurred:
                await HandleClassificationOccurredAsync(payload, contact, catalogSnapshot, reviewPolicy, ct);
                break;

            case CatalogEventTypes.DispatchRequested:
                await HandleDispatchRequestedAsync(payload, contact, catalogSnapshot, dispatchRepo, deptInbox, ct);
                break;

            case CatalogEventTypes.DispatchConfirmed:
                await HandleDispatchConfirmedAsync(payload, contact, ct);
                break;

            case CatalogEventTypes.ProcessingFailed:
                await HandleProcessingFailedAsync(payload, contact, ct);
                break;

            case CatalogEventTypes.ManualReviewRequested:
                await HandleManualReviewRequestedAsync(payload, contact, ct);
                break;

            case CatalogEventTypes.ManualReviewCompleted:
                await HandleManualReviewCompletedAsync(payload, contact, ct);
                break;

            default:
                logger.LogWarning("Unhandled event type: {EventType}", eventType);
                break;
        }
    }

    private Task HandleContactReceivedAsync(JsonElement payload, Contact contact, CancellationToken ct)
    {
        // ContactReceived is informational - the contact was already created and stored
        // The handoff relay already moved it to MongoDB
        return Task.CompletedTask;
    }

    private async Task HandleClassificationOccurredAsync(
        JsonElement payload,
        Contact contact,
        ICatalogSnapshotPort catalogSnapshot,
        HumanReviewPolicy reviewPolicy,
        CancellationToken ct)
    {
        // Extract classification data from payload
        var categoryCode = payload.GetProperty("categoryCode").GetString()!;
        var priority = Enum.Parse<Priority>(payload.GetProperty("priority").GetString()!, true);
        var subject = payload.GetProperty("subject").GetString()!;
        var catalogVersion = payload.GetProperty("catalogVersion").GetString();
        var problemId = payload.TryGetProperty("problemId", out var pidProp) && pidProp.ValueKind == JsonValueKind.String
            ? Guid.Parse(pidProp.GetString()!)
            : (Guid?)null;
        var needsReview = payload.GetProperty("needsReview").GetBoolean();
        var confidence = payload.GetProperty("confidence").GetDouble();

        // Validate catalog version matches published version
        var published = await catalogSnapshot.GetPublishedSnapshotAsync(ct);
        if (published is null || !string.Equals(published.CatalogVersion, catalogVersion, StringComparison.Ordinal))
        {
            logger.LogWarning("Catalog version mismatch: event={EventVersion}, published={PublishedVersion}",
                catalogVersion, published?.CatalogVersion);
            // Obsolete snapshot - require review
            contact.MoveToPendingReview();
            return;
        }

        // Validate category is enabled and has active department
        var category = published.Categories.FirstOrDefault(c => c.Code == categoryCode);
        if (category is null || !category.Enabled || category.DepartmentId == Guid.Empty)
        {
            logger.LogWarning("Category {CategoryCode} not enabled or no active department", categoryCode);
            contact.MoveToPendingReview();
            return;
        }

        // Validate problem exists in category
        var problem = category.Problems.FirstOrDefault(p => p.ProblemId == problemId);
        if (problemId.HasValue && problem is null)
        {
            logger.LogWarning("Problem {ProblemId} not found in category {CategoryCode}", problemId, categoryCode);
            contact.MoveToPendingReview();
            return;
        }

        // Apply classification or send to review
        if (needsReview || confidence < reviewPolicy.MinConfidenceThreshold)
        {
            logger.LogInformation("Classification requires review for contact {ContactId}: needsReview={NeedsReview}, confidence={Confidence}",
                contact.Id, needsReview, confidence);
            contact.MoveToPendingReview();
        }
        else
        {
            contact.ApplyClassification(
                categoryCode, priority, subject, "ai", category.DepartmentId, DateTime.UtcNow,
                catalogVersion, problemId);
        }
    }

    private async Task HandleDispatchRequestedAsync(
        JsonElement payload,
        Contact contact,
        ICatalogSnapshotPort catalogSnapshot,
        IDispatchRepository dispatchRepo,
        IDepartmentInbox deptInbox,
        CancellationToken ct)
    {
        var departmentId = payload.GetProperty("departmentId").GetGuid();
        var expectedVersion = payload.GetProperty("expectedContactVersion").GetUInt64();

        // Verify contact version matches (optimistic concurrency)
        if (contact.Version != expectedVersion)
        {
            logger.LogWarning("Contact version mismatch for dispatch: expected={Expected}, actual={Actual}",
                expectedVersion, contact.Version);
            throw new InvalidOperationException("Contact version mismatch");
        }

        // Create dispatch record
        var dispatch = Dispatch.Create(
            Guid.NewGuid(), contact.Id, departmentId, expectedVersion);
        await dispatchRepo.AddAsync(dispatch, ct);

        // Create department work item (unique by dispatchId)
        var workItem = DepartmentWorkItem.Create(
            Guid.NewGuid(), dispatch.Id, contact.Id, departmentId,
            contact.CategoryCode ?? string.Empty,
            contact.Priority ?? Priority.Normal,
            contact.Subject ?? string.Empty,
            DateTime.UtcNow);
        await deptInbox.AddAsync(workItem, ct);
    }

    private Task HandleDispatchConfirmedAsync(JsonElement payload, Contact contact, CancellationToken ct)
    {
        // Dispatch confirmed - contact is now forwarded
        contact.MarkForwarded();
        return Task.CompletedTask;
    }

    private Task HandleProcessingFailedAsync(JsonElement payload, Contact contact, CancellationToken ct)
    {
        var errorCode = payload.GetProperty("errorCode").GetString()!;
        contact.MarkFailed();
        // Failure details are stored in processing operation
        return Task.CompletedTask;
    }

    private Task HandleManualReviewRequestedAsync(JsonElement payload, Contact contact, CancellationToken ct)
    {
        // Already in PendingReview state
        return Task.CompletedTask;
    }

    private Task HandleManualReviewCompletedAsync(JsonElement payload, Contact contact, CancellationToken ct)
    {
        // Review completed - classification was applied via ReviewContact use case
        return Task.CompletedTask;
    }
}