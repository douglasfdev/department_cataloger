using LozefMesageCatalogService.Adapter.Infrastructure.Configuration;
using LozefMessageCatalogService.Core.Application.Ports;
using Microsoft.Extensions.Options;
using Wolverine;

namespace LozefMesageCatalogService.Adapter.Infrastructure.Messaging;

/// <summary>
/// Configures Wolverine RabbitMQ transport based on MessagingTopologyOptions.
/// This provides the core configuration; detailed topology is driven by appsettings via Wolverine's native configuration.
/// </summary>
public static class RabbitMqTransportConfiguration
{
    /// <summary>
    /// Applies the messaging topology to Wolverine's RabbitMQ transport.
    /// </summary>
    public static void Configure(WolverineOptions options, IOptions<MessagingTopologyOptions> topologyOptions)
    {
        var topology = topologyOptions.Value;

        // Register EventDocumentReference for publishing
        options.PublishMessage<EventDocumentReference>();

        // Configure the transports and handlers based on topology
        // The actual exchange/queue/binding configuration is handled by Wolverine's
        // native appsettings configuration, but we can apply some defaults here
        
        // We'll use Wolverine's attribute-based or convention-based routing for EventDocumentReference
        // The topology options are available for validation and programmatic access
    }
}