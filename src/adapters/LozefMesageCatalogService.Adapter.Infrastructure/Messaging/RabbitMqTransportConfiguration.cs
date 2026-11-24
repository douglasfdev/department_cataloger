using LozefMesageCatalogService.Adapter.Infrastructure.Configuration;
using LozefMessageCatalogService.Core.Application.Ports;
using Microsoft.Extensions.Options;
using Wolverine;
using Wolverine.RabbitMQ;

namespace LozefMesageCatalogService.Adapter.Infrastructure.Messaging;

/// <summary>
/// Configures Wolverine RabbitMQ transport based on MessagingTopologyOptions.
/// Registers dynamic publishing for EventDocumentReference with route-based routing key resolution.
/// </summary>
public static class RabbitMqTransportConfiguration
{
    /// <summary>
    /// Applies the messaging topology to Wolverine's RabbitMQ transport.
    /// </summary>
    /// <param name="options">Wolverine options to configure.</param>
    /// <param name="topologyOptions">Messaging topology from appsettings.</param>
    public static void Configure(WolverineOptions options, IOptions<MessagingTopologyOptions> topologyOptions)
    {
        var topology = topologyOptions?.Value ?? throw new ArgumentNullException(nameof(topologyOptions), "Messaging topology options are required.");
        
        if (topology.Exchanges.Count == 0)
            throw new InvalidOperationException("At least one exchange must be configured in Messaging:Topology.Exchanges.");
        if (topology.Routes.Count == 0)
            throw new InvalidOperationException("At least one route must be configured in Messaging:Topology.Routes.");

        // Register EventDocumentReference for dynamic publishing via the main exchange.
        // The routing key is resolved from the reference's logical route name.
        var mainExchange = topology.Exchanges.FirstOrDefault(e => string.Equals(e.Name, "catalog.events", StringComparison.OrdinalIgnoreCase))
                           ?? topology.Exchanges.First();

        options.PublishMessagesToRabbitMqExchange<EventDocumentReference>(
            mainExchange.Name,
            reference => ResolveRoutingKey(reference, topology));

        // Note: Exchanges, queues, bindings, and listeners are declared via Wolverine's
        // appsettings-driven configuration (Wolverine:RabbitMQ section) or via
        // infrastructure-as-code in production. Programmatic declaration is available
        // via RabbitMqTransport() extension but requires Wolverine 6.65+ BrokerName API.
        // The topology is validated at startup via MessagingTopologyValidator.
    }

    private static string ResolveRoutingKey(EventDocumentReference reference, MessagingTopologyOptions topology)
    {
        // Resolve route by logical name from reference.Route
        var route = topology.Routes.FirstOrDefault(r =>
            string.Equals(r.Name, reference.Route, StringComparison.OrdinalIgnoreCase));
        
        if (route is null)
        {
            throw new InvalidOperationException(
                $"No route configuration found for logical route '{reference.Route}' (event type: {reference.EventType}).");
        }

        return route.RoutingKey;
    }
}