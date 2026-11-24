using System.Text.RegularExpressions;

namespace LozefMesageCatalogService.Adapter.Infrastructure.Configuration;

/// <summary>
/// Validates messaging topology configuration on startup.
/// Rejects duplicates, unknown aliases, missing bindings/consumers, unknown handlers,
/// non-positive limits, disabled confirmations, and DLX cycles.
/// No CLR types from configuration.
/// </summary>
public sealed class MessagingTopologyValidator
{
    private readonly MessagingTopologyOptions _options;
    private readonly MessagingTopologyResolver _resolver;

    public MessagingTopologyValidator(MessagingTopologyOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _resolver = new MessagingTopologyResolver(options);
    }

    /// <summary>
    /// Validates the entire topology configuration.
    /// Throws InvalidOperationException with detailed message on any violation.
    /// </summary>
    public void Validate()
    {
        ValidateExchanges();
        ValidateQueues();
        ValidateBindings();
        ValidateRoutes();
        ValidateStores();
        ValidateHandlers();
        ValidateDefaults();
        ValidateDlxCycles();
    }

    private void ValidateExchanges()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var exchange in _options.Exchanges)
        {
            if (string.IsNullOrWhiteSpace(exchange.Name))
                throw new InvalidOperationException("Exchange name cannot be empty.");

            if (!seen.Add(exchange.Name))
                throw new InvalidOperationException($"Duplicate exchange name: '{exchange.Name}'.");

            if (!IsValidIdentifier(exchange.Name))
                throw new InvalidOperationException($"Exchange name '{exchange.Name}' contains invalid characters.");

            if (exchange.Type is not null &&
                !new[] { "direct", "topic", "fanout", "headers" }.Contains(exchange.Type, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Exchange '{exchange.Name}' has invalid type '{exchange.Type}'. Must be direct, topic, fanout, or headers.");

            if (exchange.AlternateExchange is not null &&
                !_options.Exchanges.Any(e => string.Equals(e.Name, exchange.AlternateExchange, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException($"Exchange '{exchange.Name}' references unknown alternate exchange '{exchange.AlternateExchange}'.");
        }

        if (_options.Exchanges.Count == 0)
            throw new InvalidOperationException("At least one exchange must be configured.");
    }

    private void ValidateQueues()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var queue in _options.Queues)
        {
            if (string.IsNullOrWhiteSpace(queue.Name))
                throw new InvalidOperationException("Queue name cannot be empty.");

            if (!seen.Add(queue.Name))
                throw new InvalidOperationException($"Duplicate queue name: '{queue.Name}'.");

            if (!IsValidIdentifier(queue.Name))
                throw new InvalidOperationException($"Queue name '{queue.Name}' contains invalid characters.");

            if (queue.Type is not null &&
                !new[] { "quorum", "classic" }.Contains(queue.Type, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Queue '{queue.Name}' has invalid type '{queue.Type}'. Must be quorum or classic.");

            if (queue.Handler is not null && !_options.Handlers.Contains(queue.Handler, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Queue '{queue.Name}' references unknown handler '{queue.Handler}'.");

            if (queue.Prefetch is <= 0)
                throw new InvalidOperationException($"Queue '{queue.Name}' prefetch must be positive.");

            if (queue.Concurrency is <= 0)
                throw new InvalidOperationException($"Queue '{queue.Name}' concurrency must be positive.");

            if (queue.MaxRetries is < 0)
                throw new InvalidOperationException($"Queue '{queue.Name}' maxRetries cannot be negative.");

            if (queue.BackoffMs is <= 0)
                throw new InvalidOperationException($"Queue '{queue.Name}' backoffMs must be positive.");

            if (queue.MaxBackoffMs is <= 0)
                throw new InvalidOperationException($"Queue '{queue.Name}' maxBackoffMs must be positive.");

            if (queue.DeadLetterExchange is not null &&
                !_options.Exchanges.Any(e => string.Equals(e.Name, queue.DeadLetterExchange, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException($"Queue '{queue.Name}' references unknown dead letter exchange '{queue.DeadLetterExchange}'.");
        }

        if (_options.Queues.Count == 0)
            throw new InvalidOperationException("At least one queue must be configured.");
    }

    private void ValidateBindings()
    {
        var seen = new HashSet<(string Exchange, string Queue, string RoutingKey)>();

        foreach (var binding in _options.Bindings)
        {
            if (string.IsNullOrWhiteSpace(binding.Exchange))
                throw new InvalidOperationException("Binding exchange cannot be empty.");

            if (string.IsNullOrWhiteSpace(binding.Queue))
                throw new InvalidOperationException("Binding queue cannot be empty.");

            if (string.IsNullOrWhiteSpace(binding.RoutingKey))
                throw new InvalidOperationException("Binding routing key cannot be empty.");

            if (!_options.Exchanges.Any(e => string.Equals(e.Name, binding.Exchange, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException($"Binding references unknown exchange '{binding.Exchange}'.");

            if (!_options.Queues.Any(q => string.Equals(q.Name, binding.Queue, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException($"Binding references unknown queue '{binding.Queue}'.");

            var key = (binding.Exchange, binding.Queue, binding.RoutingKey);
            if (!seen.Add(key))
                throw new InvalidOperationException($"Duplicate binding: exchange='{binding.Exchange}', queue='{binding.Queue}', routingKey='{binding.RoutingKey}'.");
        }

        // Ensure every queue has at least one binding (except if it's a DLQ/unrouted with alternate exchange)
        foreach (var queue in _options.Queues)
        {
            var hasBinding = _options.Bindings.Any(b =>
                string.Equals(b.Queue, queue.Name, StringComparison.OrdinalIgnoreCase));

            var hasAlternateExchange = _options.Exchanges.Any(e =>
                string.Equals(e.Name, queue.DeadLetterExchange ?? _options.Defaults.DeadLetterExchange, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(e.AlternateExchange, queue.Name, StringComparison.OrdinalIgnoreCase));

            if (!hasBinding && !hasAlternateExchange)
            {
                // Check if this queue is a DLQ/unrouted that might receive via alternate exchange
                var isDlqOrUnrouted = queue.Name.Contains("dlq", StringComparison.OrdinalIgnoreCase) ||
                                     queue.Name.Contains("unrouted", StringComparison.OrdinalIgnoreCase) ||
                                     queue.Name.Contains("failure", StringComparison.OrdinalIgnoreCase);

                if (!isDlqOrUnrouted)
                    throw new InvalidOperationException($"Queue '{queue.Name}' has no bindings and no alternate exchange routing.");
            }
        }
    }

    private void ValidateRoutes()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var route in _options.Routes)
        {
            if (string.IsNullOrWhiteSpace(route.Name))
                throw new InvalidOperationException("Route name cannot be empty.");

            if (!seen.Add(route.Name))
                throw new InvalidOperationException($"Duplicate route name: '{route.Name}'.");

            if (string.IsNullOrWhiteSpace(route.EventType))
                throw new InvalidOperationException($"Route '{route.Name}' eventType cannot be empty.");

            if (string.IsNullOrWhiteSpace(route.Exchange))
                throw new InvalidOperationException($"Route '{route.Name}' exchange cannot be empty.");

            if (!_options.Exchanges.Any(e => string.Equals(e.Name, route.Exchange, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException($"Route '{route.Name}' references unknown exchange '{route.Exchange}'.");

            if (string.IsNullOrWhiteSpace(route.RoutingKey))
                throw new InvalidOperationException($"Route '{route.Name}' routingKey cannot be empty.");
        }

        if (_options.Routes.Count == 0)
            throw new InvalidOperationException("At least one route must be configured.");
    }

    private void ValidateStores()
    {
        foreach (var store in _options.Stores)
        {
            if (string.IsNullOrWhiteSpace(store.Key))
                throw new InvalidOperationException("Store alias cannot be empty.");

            if (string.IsNullOrWhiteSpace(store.Value.Collection))
                throw new InvalidOperationException($"Store alias '{store.Key}' collection cannot be empty.");
        }
    }

    private void ValidateHandlers()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var handler in _options.Handlers)
        {
            if (string.IsNullOrWhiteSpace(handler))
                throw new InvalidOperationException("Handler name cannot be empty.");

            if (!seen.Add(handler))
                throw new InvalidOperationException($"Duplicate handler name: '{handler}'.");
        }

        // Ensure every referenced handler is known
        foreach (var queue in _options.Queues)
        {
            if (queue.Handler is not null && !_options.Handlers.Contains(queue.Handler, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Queue '{queue.Name}' references unknown handler '{queue.Handler}'.");
        }
    }

    private void ValidateDefaults()
    {
        if (_options.Defaults.Prefetch <= 0)
            throw new InvalidOperationException("Defaults.prefetch must be positive.");

        if (_options.Defaults.Concurrency <= 0)
            throw new InvalidOperationException("Defaults.concurrency must be positive.");

        if (_options.Defaults.MaxRetries < 0)
            throw new InvalidOperationException("Defaults.maxRetries cannot be negative.");

        if (_options.Defaults.BackoffMs <= 0)
            throw new InvalidOperationException("Defaults.backoffMs must be positive.");

        if (_options.Defaults.MaxBackoffMs <= 0)
            throw new InvalidOperationException("Defaults.maxBackoffMs must be positive.");

        if (!_options.Defaults.PublisherConfirms)
            throw new InvalidOperationException("Defaults.publisherConfirms must be true (confirms required).");

        if (!string.IsNullOrWhiteSpace(_options.Defaults.DeadLetterExchange) &&
            !_options.Exchanges.Any(e => string.Equals(e.Name, _options.Defaults.DeadLetterExchange, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"Defaults.deadLetterExchange references unknown exchange '{_options.Defaults.DeadLetterExchange}'.");

        if (!string.IsNullOrWhiteSpace(_options.Defaults.AlternateExchange) &&
            !_options.Exchanges.Any(e => string.Equals(e.Name, _options.Defaults.AlternateExchange, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"Defaults.alternateExchange references unknown exchange '{_options.Defaults.AlternateExchange}'.");
    }

    private void ValidateDlxCycles()
    {
        // Build graph of DLX relationships
        var dlxGraph = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var exchange in _options.Exchanges)
        {
            if (!string.IsNullOrWhiteSpace(exchange.AlternateExchange))
                dlxGraph[exchange.Name] = exchange.AlternateExchange;
        }

        foreach (var queue in _options.Queues)
        {
            var dlx = queue.DeadLetterExchange ?? _options.Defaults.DeadLetterExchange;
            if (!string.IsNullOrWhiteSpace(dlx))
            {
                // Queue's DLX points to an exchange; check if that exchange's alternate points back
                if (dlxGraph.TryGetValue(dlx, out var alternate) &&
                    string.Equals(alternate, queue.Name, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException($"DLX cycle detected: queue '{queue.Name}' → exchange '{dlx}' (alternate) → queue '{queue.Name}'.");
                }
            }
        }

        // Check for cycles in exchange alternate chain
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var recStack = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        bool HasCycle(string node)
        {
            visited.Add(node);
            recStack.Add(node);

            if (dlxGraph.TryGetValue(node, out var next))
            {
                if (!visited.Contains(next))
                {
                    if (HasCycle(next)) return true;
                }
                else if (recStack.Contains(next))
                {
                    return true;
                }
            }

            recStack.Remove(node);
            return false;
        }

        foreach (var node in dlxGraph.Keys)
        {
            if (!visited.Contains(node) && HasCycle(node))
                throw new InvalidOperationException($"DLX cycle detected in alternate exchange chain starting at '{node}'.");
        }
    }

    private static bool IsValidIdentifier(string name)
    {
        // RabbitMQ naming rules: alphanumeric, hyphen, underscore, dot; not starting with amq.
        if (name.StartsWith("amq.", StringComparison.OrdinalIgnoreCase))
            return false;

        return Regex.IsMatch(name, @"^[a-zA-Z0-9._-]+$");
    }
}