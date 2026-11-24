using LozefMesageCatalogService.Adapter.Infrastructure.Configuration;
using LozefMessageCatalogService.Core.Application.Ports;
using Microsoft.Extensions.Options;
using Wolverine;
using Wolverine.EntityFrameworkCore;

namespace LozefMesageCatalogService.Adapter.Infrastructure.Messaging;

/// <summary>
/// Wolverine-based publisher for EventDocumentReference.
/// Enqueues through the EF Core outbox so the reference is persisted in the same
/// PostgreSQL transaction as the caller's business changes.
/// No in-memory fallback, no direct RabbitMQ.Client dependency.
/// </summary>
public sealed class WolverineEventReferencePublisher(
    IDbContextOutbox outbox,
    IOptions<MessagingTopologyOptions> topologyOptions) : IEventReferencePublisher
{
    private readonly MessagingTopologyOptions _topology = topologyOptions?.Value ?? new MessagingTopologyOptions();

    public async Task PublishAsync(EventDocumentReference reference, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(reference);

        // Validate route exists in configuration (fail-closed: no fallback)
        var route = ResolveRoute(reference.Route);
        if (route is null)
        {
            throw new InvalidOperationException(
                $"No route configuration found for logical route '{reference.Route}' (event type: {reference.EventType}).");
        }

        // Enqueue via the Wolverine EF Core outbox. The caller must have
        // enrolled the DbContext (outbox.Enroll(db)) before calling this.
        // The reference is flushed only when SaveChangesAndFlushMessagesAsync is called.
        // Wolverine's PublishAsync has no CancellationToken overload; cancellation is
        // observed by the caller's transaction and loop, not by the local enqueue.
        ct.ThrowIfCancellationRequested();
        await outbox.PublishAsync(reference);
    }

    private EffectiveRoute? ResolveRoute(string routeName)
    {
        if (string.IsNullOrWhiteSpace(routeName))
            return null;

        var route = _topology.Routes.FirstOrDefault(r =>
            string.Equals(r.Name, routeName, StringComparison.OrdinalIgnoreCase));
        if (route is null)
            return null;

        return new EffectiveRoute
        {
            Name = route.Name,
            EventType = route.EventType,
            Exchange = route.Exchange,
            RoutingKey = route.RoutingKey,
            PublisherConfirms = route.PublisherConfirms
        };
    }
}