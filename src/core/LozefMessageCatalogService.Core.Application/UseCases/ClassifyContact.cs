using System.Diagnostics;
using System.Text.Json;
using LozefMessageCatalogService.Core.Application.Common;
using LozefMessageCatalogService.Core.Application.Errors;
using LozefMessageCatalogService.Core.Application.Policies;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Application.Telemetry;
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
    IOperationalOccurrenceStore occurrences,
    IMessageClassifier classifier,
    IClassificationPolicy classificationPolicy,
    IUnitOfWork unitOfWork,
    IClock clock)
{
    public async Task ExecuteAsync(Guid contactId, int generation, string leaseOwner, long fencingToken, ulong operationVersion, CancellationToken ct)
    {
        using var classifySpan = ActivitySources.Instance.StartActivity("classify_contact", ActivityKind.Internal);
        
        var contact = await contacts.GetByIdAsync(contactId, ct)
            ?? throw new NotFoundException($"Contact {contactId} not found.");

        var operation = await operations.GetByGenerationAsync(contactId, ProcessingStage.Classify, generation, ct)
            ?? throw new PreconditionFailedException("Classification operation not found.");

        // Replays of an already completed operation are idempotent: never reclassify or re-emit.
        if (operation.Status == ProcessingStatus.Completed)
        {
            if (classifySpan?.IsAllDataRequested == true)
            {
                classifySpan.SetTag("contact.id", contactId.ToString());
                classifySpan.SetTag("operation.idempotent_replay", true);
            }
            return;
        }

        EnsureLease(operation, leaseOwner, fencingToken, operationVersion);

        // The contact version observed before the AI call is the optimistic precondition for the
        // result write. A concurrent change makes this attempt lose instead of overwriting.
        var expectedContactVersion = contact.Version;

        var enabledCategories = await departments.GetEnabledCategoriesAsync(ct);
        var categoryCodes = enabledCategories.Select(c => c.Code).ToArray();

        if (classifySpan?.IsAllDataRequested == true)
        {
            classifySpan.SetTag("contact.id", contactId.ToString());
            classifySpan.SetTag("operation.id", operation.Id.ToString());
            classifySpan.SetTag("operation.generation", generation);
        }

        var traceId = Activity.Current?.TraceId.ToString();
        var spanId = Activity.Current?.SpanId.ToString();

        // The AI call happens outside any database transaction so a slow provider never holds
        // locks. The persisted lease bounds the work and the fencing token guards the commit.
        var aiStartedAt = clock.UtcNow;
        
        using var aiSpan = ActivitySources.Instance.StartActivity("ai_classification", ActivityKind.Client);
        
        await occurrences.AppendAsync(
            contact.Id, OperationalStage.Classify, OperationalKind.ClassifyStarted,
            aiStartedAt, operation.Id, traceId: traceId, spanId: spanId, ct: ct);

        var result = await classifier.ClassifyAsync(contact, categoryCodes, ct);
        
        // DEBUG: Log the AI result
        System.Console.WriteLine($"[CLASSIFY] AI Result: NeedsReview={result.NeedsReview}, CategoryCode={result.CategoryCode}, Priority={result.Priority}, Subject={result.Subject}, ReasonCode={result.ReasonCode}, Confidence={result.Confidence}, ProblemId={result.ProblemId}, CatalogVersion={result.CatalogVersion}");
        
        var aiEndedAt = clock.UtcNow;
        var aiDuration = (int)(aiEndedAt - aiStartedAt).TotalSeconds;
        
        if (aiSpan?.IsAllDataRequested == true)
        {
            aiSpan.SetTag("ai.duration_seconds", aiDuration);
            aiSpan.SetTag("ai.needs_review", result.NeedsReview);
            if (result.CategoryCode != null)
            {
                aiSpan.SetTag("ai.category_code", result.CategoryCode);
            }
        }

        Meters.AiClassificationDuration.Record(aiDuration);
        Meters.ContactsClassified.Add(1);

        await occurrences.AppendAsync(
            contact.Id, OperationalStage.Classify, OperationalKind.AiCompleted,
            aiEndedAt, operation.Id, durationSeconds: aiDuration,
            safeReasonCode: result.NeedsReview ? "review_required" : null,
            traceId: traceId, spanId: spanId, ct: ct);

        Category? category = null;
        Department? department = null;
        bool isCatalogGap = string.Equals(result.ReasonCode, "catalog_gap", StringComparison.Ordinal);
        
        // For catalog_gap: we have a category but no problemId, so we can route to department
        // For normal classification: only route if !NeedsReview
        if ((!result.NeedsReview || isCatalogGap) && result.CategoryCode is not null)
        {
            category = enabledCategories.FirstOrDefault(c => string.Equals(c.Code, result.CategoryCode, StringComparison.OrdinalIgnoreCase));
            if (category is not null)
                department = await departments.GetByIdAsync(category.DepartmentId, ct);
        }

        var autoRoute = classificationPolicy.ShouldRouteAutomatically(
            result, result.CategoryCode, category?.Enabled ?? false, department?.Active ?? false);

        // catalog_gap is a special case: category is known, department can be routed, but problemId needs review
        var routeToDepartment = autoRoute || (isCatalogGap && category is not null && department is not null);

        var now = clock.UtcNow;

        await unitOfWork.BeginTransactionAsync(ct);
        try
        {
            // Allocate the first sequence and reserve the next one for the paired event. Both are
            // written in this transaction, and the contact version guard prevents two concurrent
            // classifiers from claiming the same block.
            var seqBase = await contacts.NextSequenceAsync(contact.Id, ct);

            // Commit the validated structured result with the guarded contact write, not telemetry.
            contact.RecordAiAnalysis(JsonSerializer.Serialize(result));

            if (routeToDepartment && category is not null && department is not null)
            {
                // Route to department: create dispatch and ClassificationOccurred event
                // For catalog_gap: only ClassificationOccurred (no dispatch, no DispatchRequested)
                // For normal auto-route: both events + dispatch work item
                var isAutoRoute = !isCatalogGap && autoRoute;
                var dispatch = isAutoRoute ? Dispatch.Create(Guid.NewGuid(), contact.Id, department.Id, contact.Version) : null;
                if (dispatch is not null)
                    await dispatches.AddAsync(dispatch, ct);

                await handoffs.CreatePendingAsync(BuildEvent(
                    contact.Id, seqBase, CatalogEventTypes.ClassificationOccurred, now,
                    new
                    {
                        categoryCode = category.Code,
                        priority = result.Priority?.ToString() ?? "normal",
                        subject = contact.Subject,
                        catalogVersion = result.CatalogVersion,
                        needsReview = isCatalogGap,  // true for catalog_gap, false for normal auto-route
                        confidence = result.Confidence,
                        problemId = result.ProblemId,
                        traceId,
                        spanId
                    }), ct);

                // Only publish DispatchRequested for actual auto-route (not catalog_gap)
                if (isAutoRoute)
                {
                    await handoffs.CreatePendingAsync(BuildEvent(
                        contact.Id, seqBase + 1, CatalogEventTypes.DispatchRequested, now,
                        new
                        {
                            dispatchId = dispatch!.Id,
                            departmentId = department.Id,
                            categoryCode = category.Code,
                            expectedContactVersion = contact.Version,
                            traceId,
                            spanId
                        }), ct);
                }

                await occurrences.AppendAsync(
                    contact.Id, OperationalStage.Classify, OperationalKind.ApplyCompleted,
                    now, operation.Id, durationSeconds: 0, traceId: traceId, spanId: spanId, ct: ct);

                if (isAutoRoute)
                {
                    await occurrences.AppendAsync(
                        contact.Id, OperationalStage.Dispatch, OperationalKind.DispatchStarted,
                        now, operation.Id, traceId: traceId, spanId: spanId, ct: ct);
                }

                // For catalog_gap: contact stays in PendingReview for problemId refinement
                // For normal auto-route: contact is fully classified
                if (isCatalogGap)
                {
                    contact.MoveToPendingReview();
                    if (!await contacts.TryUpdateAsync(contact, expectedContactVersion, ct))
                        throw new PreconditionFailedException($"Contact {contactId} changed while it was being classified.");

                    // TODO: Create catalog draft for missing problem (Option 3)
                    // This would be a new event handler or service call
                    
                    if (classifySpan?.IsAllDataRequested == true)
                    {
                        classifySpan.SetTag("classification.auto_route", true);
                        classifySpan.SetTag("classification.category_code", category.Code);
                        classifySpan.SetTag("classification.department_id", department.Id.ToString());
                        classifySpan.SetTag("classification.catalog_gap", true);
                        classifySpan.SetTag("classification.review_reason", "catalog_gap");
                    }
                }
                else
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

                    if (classifySpan?.IsAllDataRequested == true)
                    {
                        classifySpan.SetTag("classification.auto_route", true);
                        classifySpan.SetTag("classification.category_code", category.Code);
                        classifySpan.SetTag("classification.department_id", department.Id.ToString());
                        if (dispatch is not null)
                            classifySpan.SetTag("classification.dispatch_id", dispatch.Id.ToString());
                    }
                }
            }
            else
            {
                contact.MoveToPendingReview();

                if (!await contacts.TryUpdateAsync(contact, expectedContactVersion, ct))
                    throw new PreconditionFailedException($"Contact {contactId} changed while it was being classified.");

                await handoffs.CreatePendingAsync(BuildEvent(
                    contact.Id, seqBase, CatalogEventTypes.ManualReviewRequested, now,
                    new
                    {
                        reason = result.ReviewReason ?? "classification_inconclusive",
                        needsReview = true,
                        confidence = result.Confidence,
                        catalogVersion = result.CatalogVersion,
                        traceId,
                        spanId
                    }), ct);

                await occurrences.AppendAsync(
                    contact.Id, OperationalStage.Classify, OperationalKind.ReviewRequired,
                    now, operation.Id, safeReasonCode: "review_required",
                    traceId: traceId, spanId: spanId, ct: ct);

                if (classifySpan?.IsAllDataRequested == true)
                {
                    classifySpan.SetTag("classification.auto_route", false);
                    classifySpan.SetTag("classification.review_required", true);
                    classifySpan.SetTag("classification.review_reason", result.ReviewReason ?? "classification_inconclusive");
                }
            }

            operation.Complete(leaseOwner, fencingToken, operationVersion);

            if (!await operations.TryUpdateAsync(operation, operationVersion, ct))
                throw new PreconditionFailedException($"Operation {operation.Id} changed while it was being completed.");

            await unitOfWork.CommitAsync(ct);

            if (classifySpan?.IsAllDataRequested == true)
            {
                classifySpan.SetTag("operation.completed", true);
            }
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
