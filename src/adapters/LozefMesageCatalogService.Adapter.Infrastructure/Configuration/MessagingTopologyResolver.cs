using System.Collections.Immutable;

namespace LozefMesageCatalogService.Adapter.Infrastructure.Configuration;

/// <summary>
/// Resolves effective messaging topology from configuration.
/// Precedence: Defaults → Exchange/Queue overrides → explicit Bindings/Routes.
/// Bindings are replaced entirely (not merged by index).
/// </summary>
public sealed class MessagingTopologyResolver
{
    private readonly MessagingTopologyOptions _options;
    private readonly ImmutableDictionary<string, ExchangeOptions> _exchangesByName;
    private readonly ImmutableDictionary<string, QueueOptions> _queuesByName;
    private readonly ImmutableDictionary<string, RouteOptions> _routesByName;
    private readonly ImmutableDictionary<string, StoreAliasOptions> _storesByAlias;

    public MessagingTopologyResolver(MessagingTopologyOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));

        _exchangesByName = options.Exchanges.ToImmutableDictionary(e => e.Name, StringComparer.OrdinalIgnoreCase);
        _queuesByName = options.Queues.ToImmutableDictionary(q => q.Name, StringComparer.OrdinalIgnoreCase);
        _routesByName = options.Routes.ToImmutableDictionary(r => r.Name, StringComparer.OrdinalIgnoreCase);
        _storesByAlias = options.Stores.ToImmutableDictionary(s => s.Key, s => s.Value, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Gets effective exchange configuration with defaults applied.</summary>
    public EffectiveExchange GetExchange(string name)
    {
        if (!_exchangesByName.TryGetValue(name, out var exchange))
            throw new InvalidOperationException($"Exchange '{name}' not found in topology configuration.");

        return new EffectiveExchange
        {
            Name = exchange.Name,
            Type = exchange.Type ?? _options.Defaults.ExchangeType,
            Durable = exchange.Durable ?? _options.Defaults.ExchangeDurable,
            AlternateExchange = exchange.AlternateExchange ?? _options.Defaults.AlternateExchange,
            Arguments = exchange.Arguments
        };
    }

    /// <summary>Gets effective queue configuration with defaults applied.</summary>
    public EffectiveQueue GetQueue(string name)
    {
        if (!_queuesByName.TryGetValue(name, out var queue))
            throw new InvalidOperationException($"Queue '{name}' not found in topology configuration.");

        return new EffectiveQueue
        {
            Name = queue.Name,
            Durable = queue.Durable ?? _options.Defaults.QueueDurable,
            Type = queue.Type ?? _options.Defaults.QueueType,
            Handler = queue.Handler,
            Prefetch = queue.Prefetch ?? _options.Defaults.Prefetch,
            Concurrency = queue.Concurrency ?? _options.Defaults.Concurrency,
            MaxRetries = queue.MaxRetries ?? _options.Defaults.MaxRetries,
            BackoffMs = queue.BackoffMs ?? _options.Defaults.BackoffMs,
            MaxBackoffMs = queue.MaxBackoffMs ?? _options.Defaults.MaxBackoffMs,
            DeadLetterExchange = queue.DeadLetterExchange ?? _options.Defaults.DeadLetterExchange,
            Arguments = queue.Arguments
        };
    }

    /// <summary>Gets all bindings for an exchange.</summary>
    public IReadOnlyList<EffectiveBinding> GetBindingsForExchange(string exchangeName)
    {
        return _options.Bindings
            .Where(b => string.Equals(b.Exchange, exchangeName, StringComparison.OrdinalIgnoreCase))
            .Select(b => new EffectiveBinding
            {
                Exchange = b.Exchange,
                Queue = b.Queue,
                RoutingKey = b.RoutingKey,
                Arguments = b.Arguments
            })
            .ToImmutableList();
    }

    /// <summary>Gets all bindings for a queue.</summary>
    public IReadOnlyList<EffectiveBinding> GetBindingsForQueue(string queueName)
    {
        return _options.Bindings
            .Where(b => string.Equals(b.Queue, queueName, StringComparison.OrdinalIgnoreCase))
            .Select(b => new EffectiveBinding
            {
                Exchange = b.Exchange,
                Queue = b.Queue,
                RoutingKey = b.RoutingKey,
                Arguments = b.Arguments
            })
            .ToImmutableList();
    }

    /// <summary>Gets route by logical name.</summary>
    public EffectiveRoute GetRoute(string routeName)
    {
        if (!_routesByName.TryGetValue(routeName, out var route))
            throw new InvalidOperationException($"Route '{routeName}' not found in topology configuration.");

        return new EffectiveRoute
        {
            Name = route.Name,
            EventType = route.EventType,
            Exchange = route.Exchange,
            RoutingKey = route.RoutingKey,
            PublisherConfirms = route.PublisherConfirms
        };
    }

    /// <summary>
    /// Resolves the destination queue name for a logical route by matching the route's
    /// exchange + routing key against configured bindings. Returns null if no binding matches.
    /// </summary>
    public string? ResolveQueueForRoute(string routeName)
    {
        if (!_routesByName.TryGetValue(routeName, out var route))
            return null;

        var binding = _options.Bindings.FirstOrDefault(b =>
            string.Equals(b.Exchange, route.Exchange, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(b.RoutingKey, route.RoutingKey, StringComparison.OrdinalIgnoreCase));

        return binding?.Queue;
    }

    /// <summary>Finds route by event type.</summary>
    public EffectiveRoute? FindRouteByEventType(string eventType)
    {
        var route = _routesByName.Values.FirstOrDefault(r =>
            string.Equals(r.EventType, eventType, StringComparison.OrdinalIgnoreCase));

        return route != null ? new EffectiveRoute
        {
            Name = route.Name,
            EventType = route.EventType,
            Exchange = route.Exchange,
            RoutingKey = route.RoutingKey,
            PublisherConfirms = route.PublisherConfirms
        } : null;
    }

    /// <summary>Gets store alias configuration.</summary>
    public StoreAliasOptions GetStore(string alias)
    {
        if (!_storesByAlias.TryGetValue(alias, out var store))
            throw new InvalidOperationException($"Store alias '{alias}' not found in topology configuration.");

        return store;
    }

    /// <summary>Validates that a handler is known.</summary>
    public bool IsKnownHandler(string handler) =>
        _options.Handlers.Contains(handler, StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets all known handlers.</summary>
    public IReadOnlyList<string> GetKnownHandlers() => _options.Handlers;

    /// <summary>Gets all queue names.</summary>
    public IReadOnlyList<string> GetQueueNames() => _queuesByName.Keys.ToImmutableList();

    /// <summary>Gets all exchange names.</summary>
    public IReadOnlyList<string> GetExchangeNames() => _exchangesByName.Keys.ToImmutableList();

    /// <summary>Gets all route names.</summary>
    public IReadOnlyList<string> GetRouteNames() => _routesByName.Keys.ToImmutableList();
}

/// <summary>Effective exchange configuration with defaults applied.</summary>
public sealed class EffectiveExchange
{
    public string Name { get; init; } = string.Empty;
    public string Type { get; init; } = string.Empty;
    public bool Durable { get; init; }
    public string? AlternateExchange { get; init; }
    public IReadOnlyDictionary<string, object>? Arguments { get; init; }
}

/// <summary>Effective queue configuration with defaults applied.</summary>
public sealed class EffectiveQueue
{
    public string Name { get; init; } = string.Empty;
    public bool Durable { get; init; }
    public string Type { get; init; } = string.Empty;
    public string? Handler { get; init; }
    public ushort Prefetch { get; init; }
    public int Concurrency { get; init; }
    public int MaxRetries { get; init; }
    public int BackoffMs { get; init; }
    public int MaxBackoffMs { get; init; }
    public string? DeadLetterExchange { get; init; }
    public IReadOnlyDictionary<string, object>? Arguments { get; init; }
}

/// <summary>Effective binding (exchange → queue with routing key).</summary>
public sealed class EffectiveBinding
{
    public string Exchange { get; init; } = string.Empty;
    public string Queue { get; init; } = string.Empty;
    public string RoutingKey { get; init; } = string.Empty;
    public IReadOnlyDictionary<string, object>? Arguments { get; init; }
}

/// <summary>Effective route (logical route → exchange + routing key).</summary>
public sealed class EffectiveRoute
{
    public string Name { get; init; } = string.Empty;
    public string EventType { get; init; } = string.Empty;
    public string Exchange { get; init; } = string.Empty;
    public string RoutingKey { get; init; } = string.Empty;
    public bool PublisherConfirms { get; init; }
}