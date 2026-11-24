using System.Text.Json;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Domain.Events;
using LozefMesageCatalogService.Adapter.Infrastructure.Configuration;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging;

namespace LozefMesageCatalogService.Adapter.Infrastructure.Messaging;

/// <summary>
/// Handles EventDocumentReference by validating, retrieving the document from MongoDB,
/// and dispatching to the appropriate handler based on event type.
/// Owns the PostgreSQL transaction (begins, commits, rolls back on failure).
/// Fail-closed: invalid schema, unknown types, missing documents cause retries/quarantine.
/// </summary>
public sealed class EventDocumentReferenceHandler(
    IUnitOfWork unitOfWork,
    IEventDocumentStore documentStore,
    MessagingTopologyResolver topologyResolver,
    CatalogEventHandlers catalogEventHandlers,
    ILogger<EventDocumentReferenceHandler> logger) : IEventDocumentReferenceHandler
{
    // Allowed event types aligned with CatalogEventTypes constants (contract)
    private static readonly HashSet<string> AllowedEventTypes = new(StringComparer.OrdinalIgnoreCase)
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
        ArgumentNullException.ThrowIfNull(reference);

        logger.LogDebug("Handling EventDocumentReference: {EventId} {EventType}", reference.EventId, reference.EventType);

        // 1. Validate schema version (current is 1)
        if (reference.SchemaVersion != 1)
        {
            logger.LogWarning("Unsupported schema version {SchemaVersion} for event {EventId}", reference.SchemaVersion, reference.EventId);
            throw new InvalidOperationException($"Unsupported schema version: {reference.SchemaVersion}");
        }

        // 2. Validate event type is in allowed registry
        if (!AllowedEventTypes.Contains(reference.EventType))
        {
            logger.LogWarning("Unknown event type {EventType} for event {EventId}", reference.EventType, reference.EventId);
            throw new InvalidOperationException($"Unknown event type: {reference.EventType}");
        }

        // 3. Validate store alias exists in topology (fail-closed)
        try
        {
            topologyResolver.GetStore(reference.StoreAlias);
        }
        catch (InvalidOperationException ex)
        {
            logger.LogWarning(ex, "Unknown store alias {StoreAlias} for event {EventId}", reference.StoreAlias, reference.EventId);
            throw new InvalidOperationException($"Unknown store alias: {reference.StoreAlias}");
        }

        // 4. Validate route exists in topology (fail-closed)
        try
        {
            topologyResolver.GetRoute(reference.Route);
        }
        catch (InvalidOperationException ex)
        {
            logger.LogWarning(ex, "Unknown route {Route} for event {EventId}", reference.Route, reference.EventId);
            throw new InvalidOperationException($"Unknown route: {reference.Route}");
        }

        // 5. Retrieve document from MongoDB
        var document = await documentStore.GetAsync<JsonElement>(reference.StoreAlias, reference.EventId, ct);
        if (document is null)
        {
            logger.LogWarning("Document not found for event {EventId} in store {StoreAlias}", reference.EventId, reference.StoreAlias);
            // Missing document: throw for Wolverine retry (limited retries via queue config), 
            // not ACK success. Quarantine handled by DLQ/max-retries config.
            throw new InvalidOperationException($"Document not found: {reference.EventId}");
        }

        // 6. Validate document integrity
        if (document.EventId != reference.EventId)
        {
            logger.LogError("EventId mismatch: reference={ReferenceEventId}, document={DocumentEventId}", reference.EventId, document.EventId);
            throw new InvalidOperationException("EventId mismatch between reference and document");
        }

        if (document.Metadata.EventType != reference.EventType)
        {
            logger.LogError("EventType mismatch: reference={ReferenceEventType}, document={DocumentEventType}", reference.EventType, document.Metadata.EventType);
            throw new InvalidOperationException("EventType mismatch between reference and document");
        }

        if (!string.Equals(document.ContentHash, reference.PayloadHash, StringComparison.Ordinal))
        {
            logger.LogError("PayloadHash mismatch for event {EventId}: reference={RefHash}, document={DocHash}", reference.EventId, reference.PayloadHash, document.ContentHash);
            throw new InvalidOperationException("PayloadHash mismatch between reference and document");
        }

        // 7. Own the transaction: begin, delegate to CatalogEventHandlers, commit
        await unitOfWork.BeginTransactionAsync(ct);
        try
        {
            await catalogEventHandlers.HandleAsync(reference, ct);
            await unitOfWork.CommitAsync(ct);
        }
        catch
        {
            await unitOfWork.RollbackAsync(ct);
            throw;
        }
    }
}