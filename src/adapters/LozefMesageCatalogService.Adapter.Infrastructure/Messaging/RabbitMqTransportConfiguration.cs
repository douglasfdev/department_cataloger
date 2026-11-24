using LozefMesageCatalogService.Adapter.Infrastructure.Configuration;
using LozefMessageCatalogService.Core.Application.Ports;
using Microsoft.Extensions.Options;
using Wolverine;
using Wolverine.RabbitMQ;

namespace LozefMesageCatalogService.Adapter.Infrastructure.Messaging;

/// <summary>
/// Configures Wolverine RabbitMQ transport based on MessagingTopologyOptions.
/// Registers dynamic publishing for EventDocumentReference with route-based routing key resolution.
/// Applies retry policies and DLQ routing per queue configuration.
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

        var transport = options.UseRabbitMq().AutoProvision();
        foreach (var queue in topology.Queues)
        {
            transport.DeclareQueue(queue.Name, q =>
            {
                q.IsDurable = queue.Durable ?? topology.Defaults.QueueDurable;
                q.Arguments["x-queue-type"] = queue.Type ?? topology.Defaults.QueueType;
                var deadLetter = queue.DeadLetterExchange ?? topology.Defaults.DeadLetterExchange;
                if (!string.IsNullOrWhiteSpace(deadLetter))
                    q.Arguments["x-dead-letter-exchange"] = deadLetter;
                if (queue.Arguments is not null)
                    foreach (var argument in queue.Arguments) q.Arguments[argument.Key] = argument.Value;
            });

            // Quarantine/unrouted queues deliberately have no handler and no listener.
            if (!string.IsNullOrWhiteSpace(queue.Handler))
            {
                options.ListenToRabbitQueue(queue.Name)
                    .PreFetchCount(queue.Prefetch ?? topology.Defaults.Prefetch)
                    .MaximumParallelMessages(queue.Concurrency ?? topology.Defaults.Concurrency)
                    .UseDurableInbox();
            }
        }

        foreach (var exchange in topology.Exchanges)
        {
            transport.DeclareExchange(exchange.Name, e =>
            {
                e.ExchangeType = Enum.Parse<ExchangeType>(exchange.Type ?? topology.Defaults.ExchangeType, true);
                e.IsDurable = exchange.Durable ?? topology.Defaults.ExchangeDurable;
                var alternate = exchange.AlternateExchange ?? topology.Defaults.AlternateExchange;
                if (!string.IsNullOrWhiteSpace(alternate)) e.Arguments["alternate-exchange"] = alternate;
                if (exchange.Arguments is not null)
                    foreach (var argument in exchange.Arguments) e.Arguments[argument.Key] = argument.Value;
                foreach (var binding in topology.Bindings.Where(b => b.Exchange == exchange.Name))
                    e.BindQueue(binding.Queue, binding.RoutingKey);
            });
        }

        // Register EventDocumentReference for dynamic publishing via the main exchange.
        // The routing key is resolved from the reference's logical route name.
        var mainExchange = topology.Exchanges.FirstOrDefault(e => string.Equals(e.Name, "catalog.events", StringComparison.OrdinalIgnoreCase))
                           ?? topology.Exchanges.First();

        if (topology.Routes.Any(r => r.Exchange != mainExchange.Name))
            throw new InvalidOperationException("All reference routes must use the business exchange.");

        options.PublishMessagesToRabbitMqExchange<EventDocumentReference>(
            mainExchange.Name,
            reference => ResolveRoutingKey(reference, topology))
            .UseDurableOutbox();

        options.Discovery.IncludeType<EventDocumentReferenceHandler>();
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