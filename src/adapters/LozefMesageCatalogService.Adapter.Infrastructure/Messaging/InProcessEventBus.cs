using LozefMessageCatalogService.Core.Application.Ports;

namespace LozefMesageCatalogService.Adapter.Infrastructure.Messaging;

/// <summary>Consumer of an integration event. Implementations must be idempotent.</summary>
public interface IIntegrationEventHandler
{
    string EventType { get; }
    Task HandleAsync(OutboundEvent evt, CancellationToken ct);
}

/// <summary>
/// In-process transport used by default. It preserves the Observer contract and is replaceable by a
/// RabbitMQ/Wolverine adapter without changing domain or application code.
/// </summary>
public sealed class InProcessEventBus(IEnumerable<IIntegrationEventHandler> handlers) : IIntegrationEventBus
{
    public async Task PublishAsync(OutboundEvent evt, CancellationToken ct)
    {
        foreach (var handler in handlers.Where(h => h.EventType == evt.EventType))
            await handler.HandleAsync(evt, ct);
    }
}