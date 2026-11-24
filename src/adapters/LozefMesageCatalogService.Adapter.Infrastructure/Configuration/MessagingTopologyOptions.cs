namespace LozefMesageCatalogService.Adapter.Infrastructure.Configuration;

/// <summary>
/// Messaging topology configuration for Wolverine/RabbitMQ.
/// Defines exchanges, queues, bindings, routes, stores, and handlers.
/// All names are configuration-only; no CLR types in configuration.
/// </summary>
public sealed class MessagingTopologyOptions
{
    /// <summary>Default values inherited by exchanges/queues unless overridden.</summary>
    public TopologyDefaults Defaults { get; set; } = new();

    /// <summary>Business exchanges (initially ONE direct exchange 'catalog.events').</summary>
    public IReadOnlyList<ExchangeOptions> Exchanges { get; set; } = [];

    /// <summary>Technical queues (classify, dispatch, failures, DLQ, unrouted).</summary>
    public IReadOnlyList<QueueOptions> Queues { get; set; } = [];

    /// <summary>Explicit bindings (exchange → queue with routing key). Replaced entirely, not merged by index.</summary>
    public IReadOnlyList<BindingOptions> Bindings { get; set; } = [];

    /// <summary>Logical routes mapping eventType/route to exchange + routing key.</summary>
    public IReadOnlyList<RouteOptions> Routes { get; set; } = [];

    /// <summary>Document store aliases (resolves to Mongo collection at runtime).</summary>
    public IReadOnlyDictionary<string, StoreAliasOptions> Stores { get; set; } = new Dictionary<string, StoreAliasOptions>();

    /// <summary>Known handler capabilities (by name, not CLR type).</summary>
    public IReadOnlyList<string> Handlers { get; set; } = [];
}

/// <summary>Default values for topology elements.</summary>
public sealed class TopologyDefaults
{
    /// <summary>Exchange type (direct, topic, fanout, headers).</summary>
    public string ExchangeType { get; set; } = "direct";

    /// <summary>Exchange durability.</summary>
    public bool ExchangeDurable { get; set; } = true;

    /// <summary>Queue durability.</summary>
    public bool QueueDurable { get; set; } = true;

    /// <summary>Queue type (quorum, classic).</summary>
    public string QueueType { get; set; } = "quorum";

    /// <summary>Message persistence.</summary>
    public bool PersistentMessages { get; set; } = true;

    /// <summary>Publisher confirms required.</summary>
    public bool PublisherConfirms { get; set; } = true;

    public bool PublisherConfirmationTracking { get; set; } = true;
    public int DeliveryLimit { get; set; } = 20;

    /// <summary>Consumer prefetch count.</summary>
    public ushort Prefetch { get; set; } = 10;

    /// <summary>Consumer concurrency limit.</summary>
    public int Concurrency { get; set; } = 4;

    /// <summary>Maximum retry attempts.</summary>
    public int MaxRetries { get; set; } = 3;

    /// <summary>Initial backoff in milliseconds.</summary>
    public int BackoffMs { get; set; } = 1000;

    /// <summary>Maximum backoff in milliseconds.</summary>
    public int MaxBackoffMs { get; set; } = 30000;

    /// <summary>Dead letter exchange name (optional).</summary>
    public string? DeadLetterExchange { get; set; }

    /// <summary>Alternate exchange for unroutable messages (optional).</summary>
    public string? AlternateExchange { get; set; }
}

/// <summary>Exchange configuration.</summary>
public sealed class ExchangeOptions
{
    /// <summary>Unique exchange name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Exchange type (overrides Defaults.ExchangeType).</summary>
    public string? Type { get; set; }

    /// <summary>Durability (overrides Defaults.ExchangeDurable).</summary>
    public bool? Durable { get; set; }

    /// <summary>Alternate exchange for unroutable messages (overrides Defaults.AlternateExchange).</summary>
    public string? AlternateExchange { get; set; }

    /// <summary>Additional arguments.</summary>
    public IReadOnlyDictionary<string, object>? Arguments { get; set; }
}

/// <summary>Queue configuration.</summary>
public sealed class QueueOptions
{
    /// <summary>Unique queue name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Durability (overrides Defaults.QueueDurable).</summary>
    public bool? Durable { get; set; }

    /// <summary>Queue type (overrides Defaults.QueueType).</summary>
    public string? Type { get; set; }

    /// <summary>Handler capability name (from Handlers list, not CLR type).</summary>
    public string? Handler { get; set; }

    /// <summary>Prefetch (overrides Defaults.Prefetch).</summary>
    public ushort? Prefetch { get; set; }

    /// <summary>Concurrency (overrides Defaults.Concurrency).</summary>
    public int? Concurrency { get; set; }

    /// <summary>Max retries (overrides Defaults.MaxRetries).</summary>
    public int? MaxRetries { get; set; }

    /// <summary>Backoff ms (overrides Defaults.BackoffMs).</summary>
    public int? BackoffMs { get; set; }

    /// <summary>Max backoff ms (overrides Defaults.MaxBackoffMs).</summary>
    public int? MaxBackoffMs { get; set; }

    /// <summary>Dead letter exchange (overrides Defaults.DeadLetterExchange).</summary>
    public string? DeadLetterExchange { get; set; }

    /// <summary>Additional arguments.</summary>
    public IReadOnlyDictionary<string, object>? Arguments { get; set; }
}

/// <summary>Explicit binding: exchange → queue with routing key.</summary>
public sealed class BindingOptions
{
    /// <summary>Source exchange name.</summary>
    public string Exchange { get; set; } = string.Empty;

    /// <summary>Destination queue name.</summary>
    public string Queue { get; set; } = string.Empty;

    /// <summary>Routing key.</summary>
    public string RoutingKey { get; set; } = string.Empty;

    /// <summary>Additional arguments.</summary>
    public IReadOnlyDictionary<string, object>? Arguments { get; set; }
}

/// <summary>Logical route: eventType/route → exchange + routing key.</summary>
public sealed class RouteOptions
{
    /// <summary>Logical route name (used by IEventReferencePublisher).</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Event type this route applies to.</summary>
    public string EventType { get; set; } = string.Empty;

    /// <summary>Target exchange name.</summary>
    public string Exchange { get; set; } = string.Empty;

    /// <summary>Routing key to use when publishing.</summary>
    public string RoutingKey { get; set; } = string.Empty;

    /// <summary>Whether publisher confirms are required for this route.</summary>
    public bool PublisherConfirms { get; set; } = true;
}

/// <summary>Document store alias configuration.</summary>
public sealed class StoreAliasOptions
{
    /// <summary>MongoDB collection name.</summary>
    public string Collection { get; set; } = string.Empty;

    /// <summary>Database name (optional, uses default if not specified).</summary>
    public string? Database { get; set; }
}