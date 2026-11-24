using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace LozefMesageCatalogService.Adapter.Infrastructure.Configuration;

/// <summary>Fail-closed validation of the effective topology, before transport provisioning.</summary>
public sealed class MessagingTopologyValidator : IValidateOptions<MessagingTopologyOptions>
{
    private readonly MessagingTopologyOptions? _options;
    private static readonly string[] Capabilities = ["classify", "dispatch", "failures"];
    public MessagingTopologyValidator() { }
    public MessagingTopologyValidator(MessagingTopologyOptions options) => _options = options;
    public void Validate() => ValidateTopology(_options ?? throw new InvalidOperationException("Topology is required."));
    public ValidateOptionsResult Validate(string? name, MessagingTopologyOptions options)
    {
        try { ValidateTopology(options); return ValidateOptionsResult.Success; }
        catch (InvalidOperationException e) { return ValidateOptionsResult.Fail(e.Message); }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Names(IEnumerable<string> names, string kind)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in names)
            Require(!string.IsNullOrWhiteSpace(name) && name.Length <= 255 &&
                Regex.IsMatch(name, @"^[a-zA-Z0-9._-]+$") && !name.StartsWith("amq.", StringComparison.OrdinalIgnoreCase) && seen.Add(name),
                $"Invalid or duplicate {kind} name.");
    }

    private static void ValidateTopology(MessagingTopologyOptions o)
    {
        Require(o.Exchanges.Count > 0 && o.Queues.Count > 0 && o.Routes.Count > 0, "Exchanges, queues and routes are required.");
        Names(o.Exchanges.Select(x => x.Name), "exchange");
        Names(o.Queues.Select(x => x.Name), "queue");
        Names(o.Routes.Select(x => x.Name), "route");
        Names(o.Stores.Keys, "store");
        Names(o.Handlers, "handler");
        Require(o.Handlers.All(x => Capabilities.Contains(x, StringComparer.Ordinal)), "Unknown handler capability.");
        Require(o.Defaults.PublisherConfirms && o.Defaults.PublisherConfirmationTracking && o.Defaults.PersistentMessages,
            "Persistent messages, publisher confirmations and tracking are required.");
        Require(o.Defaults.Prefetch > 0 && o.Defaults.Concurrency > 0 && o.Defaults.MaxRetries >= 0 &&
            o.Defaults.BackoffMs > 0 && o.Defaults.MaxBackoffMs >= o.Defaults.BackoffMs && o.Defaults.DeliveryLimit > 0, "Invalid default limits/backoff.");
        Require(o.Stores.Count > 0 && o.Stores.Values.All(s => !string.IsNullOrWhiteSpace(s.Collection)), "A configured document store collection is required.");
        var resolver = new MessagingTopologyResolver(o);
        var exchanges = o.Exchanges.ToDictionary(x => x.Name, StringComparer.OrdinalIgnoreCase);
        var queues = o.Queues.ToDictionary(x => x.Name, StringComparer.OrdinalIgnoreCase);
        var graph = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        void Edge(string from, string to)
        {
            if (!graph.TryGetValue(from, out var edges)) graph[from] = edges = [];
            edges.Add(to);
        }
        foreach (var e in o.Exchanges)
        {
            var effective = resolver.GetExchange(e.Name);
            Require(effective.Type is "direct" or "fanout", "Only direct/fanout exchanges are supported.");
            Require(effective.Durable, "Exchanges must be durable.");
            if (effective.AlternateExchange is { Length: > 0 } alternate)
            {
                Require(exchanges.ContainsKey(alternate), "Unknown alternate exchange.");
                Edge("e:" + e.Name, "e:" + alternate);
            }
        }
        foreach (var q in o.Queues)
        {
            var effective = resolver.GetQueue(q.Name);
            Require(effective.Type == "quorum" && effective.Durable, "Queues must be durable quorum queues.");
            Require(effective.Prefetch > 0 && effective.Concurrency > 0 && effective.MaxRetries >= 0 &&
                effective.BackoffMs > 0 && effective.MaxBackoffMs >= effective.BackoffMs, "Invalid queue limits/backoff.");
            Require(q.Handler is null || Capabilities.Contains(q.Handler, StringComparer.Ordinal), "Unknown queue handler.");
            Require(o.Bindings.Any(b => string.Equals(b.Queue, q.Name, StringComparison.OrdinalIgnoreCase)), "Every queue requires explicit binding, including quarantine queues.");
            if (effective.DeadLetterExchange is { Length: > 0 } dlx)
            {
                Require(exchanges.ContainsKey(dlx), "Unknown dead letter exchange.");
                Edge("q:" + q.Name, "e:" + dlx);
            }
        }
        var bindings = new HashSet<string>(StringComparer.Ordinal);
        foreach (var b in o.Bindings)
        {
            Require(exchanges.ContainsKey(b.Exchange) && queues.ContainsKey(b.Queue), "Binding references an unknown resource.");
            Require(bindings.Add(b.Exchange.ToUpperInvariant() + "\0" + b.Queue.ToUpperInvariant() + "\0" + b.RoutingKey), "Duplicate binding.");
            Edge("e:" + b.Exchange, "q:" + b.Queue);
        }
        var eventTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in o.Routes)
        {
            Require(!string.IsNullOrWhiteSpace(r.EventType) && eventTypes.Add(r.EventType), "Missing or ambiguous event route.");
            Require(r.PublisherConfirms, "Route publisher confirmations are required.");
            Require(exchanges.ContainsKey(r.Exchange), "Route references unknown exchange.");
            var matches = o.Bindings.Where(b => string.Equals(b.Exchange, r.Exchange, StringComparison.OrdinalIgnoreCase) &&
                (resolver.GetExchange(r.Exchange).Type == "fanout" || b.RoutingKey == r.RoutingKey)).ToArray();
            Require(matches.Length > 0 && matches.All(b => queues[b.Queue].Handler is not null), "Route requires a binding and known consumer.");
        }
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Visit(string node)
        {
            Require(!active.Contains(node), "DLX/alternate exchange cycle detected.");
            if (!visited.Add(node)) return;
            active.Add(node);
            if (graph.TryGetValue(node, out var edges)) foreach (var next in edges) Visit(next);
            active.Remove(node);
        }
        foreach (var node in graph.Keys) Visit(node);
    }
}
