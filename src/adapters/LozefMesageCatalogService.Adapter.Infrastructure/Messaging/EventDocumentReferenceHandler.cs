using System.Text.Json;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMesageCatalogService.Adapter.Infrastructure.Configuration;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging;

namespace LozefMesageCatalogService.Adapter.Infrastructure.Messaging;

/// <summary>
/// Handles EventDocumentReference by validating, retrieving the document from MongoDB,
/// and dispatching to the appropriate handler based on event type.
/// </summary>
public sealed class EventDocumentReferenceHandler(
    IEventDocumentStore documentStore,
    IOptions<MessagingTopologyOptions> topologyOptions,
    CatalogEventHandlers catalogEventHandlers,
    ILogger<EventDocumentReferenceHandler> logger) : IEventDocumentReferenceHandler
{
    private readonly MessagingTopologyOptions _topology = topologyOptions.Value;
    private static readonly HashSet<string> AllowedEventTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "ContactReceived",
        "ClassificationCompleted",
        "ReviewRequired",
        "DispatchRequested",
        "DispatchConfirmed",
        "ProcessingAttempted",
        "ProcessingFailed",
        "ClassificationReviewed",
        "RecoveryRequested"
    };

    public async Task HandleAsync(EventDocumentReference reference, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(reference);

        logger.LogDebug("Handling EventDocumentReference: {EventId} {EventType}", reference.EventId, reference.EventType);

        // 1. Validate schema version
        if (reference.SchemaVersion != 1)
        {
            logger.LogWarning("Unsupported schema version {SchemaVersion} for event {EventId}", reference.SchemaVersion, reference.EventId);
            throw new InvalidOperationException($"Unsupported schema version: {reference.SchemaVersion}");
        }

        // 2. Validate event type is allowed
        if (!AllowedEventTypes.Contains(reference.EventType))
        {
            logger.LogWarning("Unknown event type {EventType} for event {EventId}", reference.EventType, reference.EventId);
            throw new InvalidOperationException($"Unknown event type: {reference.EventType}");
        }

        // 3. Validate store alias is configured
        if (!_topology.Stores.ContainsKey(reference.StoreAlias))
        {
            logger.LogWarning("Unknown store alias {StoreAlias} for event {EventId}", reference.StoreAlias, reference.EventId);
            throw new InvalidOperationException($"Unknown store alias: {reference.StoreAlias}");
        }

        // 4. Retrieve document from MongoDB
        var document = await documentStore.GetAsync<JsonElement>(reference.StoreAlias, reference.EventId, ct);
        if (document is null)
        {
            logger.LogWarning("Document not found for event {EventId} in store {StoreAlias}", reference.EventId, reference.StoreAlias);
            // Retry logic would be handled by Wolverine/transport layer
            throw new InvalidOperationException($"Document not found: {reference.EventId}");
        }

        // 5. Validate document integrity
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

        // 6. Delegate to CatalogEventHandlers for business logic
        await catalogEventHandlers.HandleAsync(reference, ct);
    }
}