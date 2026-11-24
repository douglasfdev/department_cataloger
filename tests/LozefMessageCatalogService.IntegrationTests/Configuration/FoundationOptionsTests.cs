using LozefMesageCatalogService.Adapter.Infrastructure.Configuration;
using Xunit;

namespace LozefMessageCatalogService.IntegrationTests.Configuration;

public sealed class FoundationOptionsTests
{
    internal static MessagingTopologyOptions Valid() => new()
    {
        Exchanges = [new() { Name = "events" }],
        Queues = [new() { Name = "work", Handler = "classify" }],
        Bindings = [new() { Exchange = "events", Queue = "work", RoutingKey = "classify" }],
        Routes = [new() { Name = "classify", EventType = "ContactReceived", Exchange = "events", RoutingKey = "classify" }],
        Handlers = ["classify"],
        Stores = new Dictionary<string, StoreAliasOptions> { ["events"] = new() { Collection = "events" } }
    };

    [Theory]
    [InlineData(0, 8000, 2000, 0.85)]
    [InlineData(10, 0, 2000, 0.85)]
    [InlineData(10, 8000, -1, 0.85)]
    [InlineData(10, 8000, 2000, double.NaN)]
    public void Catalog_limits_are_validated(int count, int chars, int tokens, double confidence)
    {
        var options = new LozefMesageCatalogService.Adapter.Infrastructure.Configuration.CatalogOptions { MaxCandidates = count, MaxCandidateChars = chars, MaxCandidateTokens = tokens, MinConfidence = confidence };
        Assert.Throws<InvalidOperationException>(() => options.Validate());
    }

    [Fact]
    public void Resolver_applies_defaults_then_exchange_then_queue_overrides()
    {
        var o = Valid();
        o.Defaults.Prefetch = 11;
        o.Queues[0].Prefetch = 3;
        o.Exchanges[0].Type = null;
        var resolver = new MessagingTopologyResolver(o);
        Assert.Equal(3, resolver.GetQueue("work").Prefetch);
        Assert.Equal("direct", resolver.GetExchange("events").Type);
        Assert.Equal("route:events:classify", $"route:{resolver.GetRoute("classify").Exchange}:{resolver.GetRoute("classify").RoutingKey}");
        Assert.Single(resolver.GetBindingsForQueue("work")); // bindings are replaced, never merged by index
    }

    [Fact]
    public void Single_queue_is_valid() => new MessagingTopologyValidator(Valid()).Validate();

    [Theory]
    [InlineData("route-binding")]
    [InlineData("consumer")]
    [InlineData("confirms")]
    [InlineData("persistent")]
    [InlineData("durability")]
    [InlineData("backoff")]
    [InlineData("handler")]
    [InlineData("dlx-cycle")]
    [InlineData("unbound-dlq")]
    [InlineData("duplicate")]
    [InlineData("event-route")]
    public void Invalid_configuration_is_rejected(string scenario)
    {
        var o = Valid();
        switch (scenario)
        {
            case "route-binding": o.Routes[0].RoutingKey = "missing"; break;
            case "consumer": o.Queues[0].Handler = null; break;
            case "confirms": o.Routes[0].PublisherConfirms = false; break;
            case "persistent": o.Defaults.PersistentMessages = false; break;
            case "durability": o.Queues[0].Durable = false; break;
            case "backoff": o.Queues[0].BackoffMs = 90000; break;
            case "handler": o.Handlers = ["System.Object"]; o.Queues[0].Handler = "System.Object"; break;
            case "dlx-cycle": o.Queues[0].DeadLetterExchange = "events"; break;
            case "unbound-dlq": o.Queues = [o.Queues[0], new() { Name = "unbound.dlq" }]; break;
            case "duplicate": o.Exchanges = [o.Exchanges[0], new() { Name = "events" }]; break;
            case "event-route": o.Routes = [o.Routes[0], new() { Name = "other", EventType = "ContactReceived", Exchange = "events", RoutingKey = "classify" }]; break;
        }
        Assert.Throws<InvalidOperationException>(() => new MessagingTopologyValidator(o).Validate());
    }
}
