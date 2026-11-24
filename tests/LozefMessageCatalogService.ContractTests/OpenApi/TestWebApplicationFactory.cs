using LozefMessageCatalogService.Adapter.WebAPI;
using LozefMessageCatalogService.Core.Utils.Configuration;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace LozefMessageCatalogService.ContractTests.OpenApi;

/// <summary>
/// Custom WebApplicationFactory that uses the isolated test stack (PostgreSQL 55432, MongoDB 57017, RabbitMQ 55672).
/// </summary>
public class TestWebApplicationFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Reset AppConfig before building the host to allow re-initialization
        AppConfig.Reset();

        builder.ConfigureAppConfiguration((context, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:PostgreSQL"] = "Host=127.0.0.1;Port=55432;Database=catalog;Username=catalog;Password=catalog",
                ["ConnectionStrings:MongoDB"] = "mongodb://catalog:catalog@127.0.0.1:57017/catalog?authSource=admin&replicaSet=rs0&uuidRepresentation=standard",
                ["Messaging:Transport"] = "RabbitMQ",
                ["Messaging:RabbitMQ:Host"] = "127.0.0.1",
                ["Messaging:RabbitMQ:Port"] = "55672",
                ["Messaging:RabbitMQ:Username"] = "catalog",
                ["Messaging:RabbitMQ:Password"] = "catalog",
                ["Messaging:RabbitMQ:VirtualHost"] = "catalog",
                ["Messaging:Topology:Defaults:ExchangeType"] = "direct",
                ["Messaging:Topology:Defaults:ExchangeDurable"] = "true",
                ["Messaging:Topology:Defaults:QueueDurable"] = "true",
                ["Messaging:Topology:Defaults:QueueType"] = "quorum",
                ["Messaging:Topology:Defaults:PersistentMessages"] = "true",
                ["Messaging:Topology:Defaults:PublisherConfirms"] = "true",
                ["Messaging:Topology:Defaults:PublisherConfirmationTracking"] = "true",
                ["Messaging:Topology:Defaults:Prefetch"] = "10",
                ["Messaging:Topology:Defaults:Concurrency"] = "4",
                ["Messaging:Topology:Defaults:MaxRetries"] = "3",
                ["Messaging:Topology:Defaults:BackoffMs"] = "1000",
                ["Messaging:Topology:Defaults:MaxBackoffMs"] = "30000",
                ["Messaging:Topology:Defaults:DeadLetterExchange"] = "catalog.dlx",
                ["Messaging:Topology:Defaults:AlternateExchange"] = "",
                ["Messaging:Topology:Defaults:DeliveryLimit"] = "10",
                ["Messaging:Topology:Exchanges:0:Name"] = "catalog.events",
                ["Messaging:Topology:Exchanges:0:Type"] = "direct",
                ["Messaging:Topology:Exchanges:0:Durable"] = "true",
                ["Messaging:Topology:Exchanges:1:Name"] = "catalog.dlx",
                ["Messaging:Topology:Exchanges:1:Type"] = "direct",
                ["Messaging:Topology:Exchanges:1:Durable"] = "true",
                ["Messaging:Topology:Exchanges:2:Name"] = "catalog.alternate",
                ["Messaging:Topology:Exchanges:2:Type"] = "direct",
                ["Messaging:Topology:Exchanges:2:Durable"] = "true",
                ["Messaging:Topology:Stores:catalog-events:Collection"] = "catalog_events",
                ["Messaging:Topology:Stores:catalog-handoff:Collection"] = "handoff_documents",
                ["Messaging:Topology:Queues:0:Name"] = "catalog.classify",
                ["Messaging:Topology:Queues:0:Durable"] = "true",
                ["Messaging:Topology:Queues:0:Type"] = "quorum",
                ["Messaging:Topology:Queues:0:Handler"] = "classify",
                ["Messaging:Topology:Queues:0:Prefetch"] = "10",
                ["Messaging:Topology:Queues:0:Concurrency"] = "4",
                ["Messaging:Topology:Queues:0:MaxRetries"] = "3",
                ["Messaging:Topology:Queues:0:DeadLetterExchange"] = "catalog.dlx",
                ["Messaging:Topology:Queues:1:Name"] = "catalog.dispatch",
                ["Messaging:Topology:Queues:1:Durable"] = "true",
                ["Messaging:Topology:Queues:1:Type"] = "quorum",
                ["Messaging:Topology:Queues:1:Handler"] = "dispatch",
                ["Messaging:Topology:Queues:1:Prefetch"] = "10",
                ["Messaging:Topology:Queues:1:Concurrency"] = "4",
                ["Messaging:Topology:Queues:1:MaxRetries"] = "3",
                ["Messaging:Topology:Queues:1:DeadLetterExchange"] = "catalog.dlx",
                ["Messaging:Topology:Queues:2:Name"] = "catalog.failures",
                ["Messaging:Topology:Queues:2:Durable"] = "true",
                ["Messaging:Topology:Queues:2:Type"] = "quorum",
                ["Messaging:Topology:Queues:2:Handler"] = "failures",
                ["Messaging:Topology:Queues:2:Prefetch"] = "5",
                ["Messaging:Topology:Queues:2:Concurrency"] = "2",
                ["Messaging:Topology:Queues:2:MaxRetries"] = "0",
                ["Messaging:Topology:Queues:2:DeadLetterExchange"] = "catalog.dlx",
                ["Messaging:Topology:Bindings:0:Exchange"] = "catalog.events",
                ["Messaging:Topology:Bindings:0:Queue"] = "catalog.classify",
                ["Messaging:Topology:Bindings:0:RoutingKey"] = "contact.received",
                ["Messaging:Topology:Bindings:1:Exchange"] = "catalog.events",
                ["Messaging:Topology:Bindings:1:Queue"] = "catalog.dispatch",
                ["Messaging:Topology:Bindings:1:RoutingKey"] = "contact.classified",
                ["Messaging:Topology:Bindings:2:Exchange"] = "catalog.events",
                ["Messaging:Topology:Bindings:2:Queue"] = "catalog.failures",
                ["Messaging:Topology:Bindings:2:RoutingKey"] = "contact.failed",
                ["Messaging:Topology:Routes:0:Name"] = "contact-received",
                ["Messaging:Topology:Routes:0:EventType"] = "ContactReceived",
                ["Messaging:Topology:Routes:0:Exchange"] = "catalog.events",
                ["Messaging:Topology:Routes:0:RoutingKey"] = "contact.received",
                ["Messaging:Topology:Routes:0:PublisherConfirms"] = "true",
                ["Messaging:Topology:Routes:1:Name"] = "contact-classified",
                ["Messaging:Topology:Routes:1:EventType"] = "ContactClassified",
                ["Messaging:Topology:Routes:1:Exchange"] = "catalog.events",
                ["Messaging:Topology:Routes:1:RoutingKey"] = "contact.classified",
                ["Messaging:Topology:Routes:1:PublisherConfirms"] = "true",
                ["Messaging:Topology:Routes:2:Name"] = "contact-failed",
                ["Messaging:Topology:Routes:2:EventType"] = "ContactFailed",
                ["Messaging:Topology:Routes:2:Exchange"] = "catalog.events",
                ["Messaging:Topology:Routes:2:RoutingKey"] = "contact.failed",
                ["Messaging:Topology:Routes:2:PublisherConfirms"] = "true",
                ["Messaging:Topology:Handlers:0"] = "classify",
                ["Messaging:Topology:Handlers:1"] = "dispatch",
                ["Messaging:Topology:Handlers:2"] = "failures",
                ["AI:Mode"] = "Fixture",
                ["Security:Jwt:SigningKey"] = "",
                ["Security:Jwt:Issuer"] = "lozef-catalog",
                ["Security:Jwt:Audience"] = "lozef-catalog-api",
                ["Security:CursorSigningSecret"] = "test-cursor-secret",
                ["App:Role"] = "Api",
                ["App:RunWorkers"] = "false"
            }!);
        });

        builder.UseEnvironment("Development");
    }
}