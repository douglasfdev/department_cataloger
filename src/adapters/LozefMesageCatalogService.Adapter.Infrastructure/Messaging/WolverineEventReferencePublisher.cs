using LozefMessageCatalogService.Core.Application.Ports;
using Wolverine;

namespace LozefMesageCatalogService.Adapter.Infrastructure.Messaging;

/// <summary>
/// Wolverine-based publisher for EventDocumentReference.
/// Uses Wolverine's built-in routing based on message type and configuration.
/// Does not depend on RabbitMQ.Client directly.
/// </summary>
public sealed class WolverineEventReferencePublisher(IMessageBus messageBus) : IEventReferencePublisher
{
    public async Task PublishAsync(EventDocumentReference reference, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(reference);

        // Publish via Wolverine - routing is handled by Wolverine's configuration
        // based on message type (EventDocumentReference) and routing attributes/conventions
        await messageBus.PublishAsync(reference);
    }
}