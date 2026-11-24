using LozefMesageCatalogService.Adapter.Infrastructure;
using LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Driver;
using DotNet.Testcontainers.Builders;
using Testcontainers.PostgreSql;
using Testcontainers.MongoDb;
using Testcontainers.RabbitMq;
using Xunit;

namespace LozefMessageCatalogService.IntegrationTests.Fixtures;

/// <summary>
/// Combined integration test fixture with PostgreSQL, MongoDB, and RabbitMQ.
/// Also provides a configured WebApplicationFactory for API tests.
/// </summary>
public sealed class IntegrationTestFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres;
    private readonly MongoDbContainer _mongo;
    private readonly RabbitMqContainer _rabbitMq;
    private IServiceProvider? _serviceProvider;
    private WebApplicationFactory<Program>? _webAppFactory;

    public IntegrationTestFixture()
    {
        _postgres = new PostgreSqlBuilder()
            .WithImage("postgres:16-alpine")
            .WithDatabase("lozef")
            .WithUsername("lozef")
            .WithPassword("lozef")
            .WithPortBinding(5432, true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilInternalTcpPortIsAvailable(5432))
            .Build();

        _mongo = new MongoDbBuilder()
            .WithImage("mongo:7-jammy")
            .WithPortBinding(27017, true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilInternalTcpPortIsAvailable(27017))
            .Build();

        _rabbitMq = new RabbitMqBuilder()
            .WithImage("rabbitmq:3.13-management-alpine")
            .WithPortBinding(5672, true)
            .WithPortBinding(15672, true)
            .WithUsername("lozef")
            .WithPassword("lozef")
            .WithWaitStrategy(Wait.ForUnixContainer().UntilInternalTcpPortIsAvailable(5672))
            .Build();
    }

    public string PostgreSqlConnectionString => _postgres.GetConnectionString();

    public string MongoDbConnectionString => _mongo.GetConnectionString();

    public string RabbitMqConnectionString => _rabbitMq.GetConnectionString();

    public string RabbitMqHost => _rabbitMq.Hostname;

    public int RabbitMqPort => _rabbitMq.GetMappedPublicPort(5672);

    public IServiceProvider ServiceProvider => _serviceProvider ?? throw new InvalidOperationException("Fixture not initialized. Call InitializeAsync first.");

    /// <summary>
    /// Creates a new scope for test isolation. Caller must dispose the scope.
    /// </summary>
    public IServiceScope CreateScope() => _serviceProvider!.CreateScope();

    public WebApplicationFactory<Program> WebAppFactory => _webAppFactory ?? throw new InvalidOperationException("Fixture not initialized. Call InitializeAsync first.");

    public HttpClient CreateClient()
    {
        var client = _webAppFactory!.CreateClient();
        // Add Development authentication headers with agent role to allow listing contacts
        client.DefaultRequestHeaders.Add("X-Dev-Subject", "test-user");
        client.DefaultRequestHeaders.Add("X-Dev-Roles", "customer,agent");
        client.DefaultRequestHeaders.Add("X-Dev-Customer", "cust-test");
        return client;
    }

    public async Task InitializeAsync()
    {
        await Task.WhenAll(
            _postgres.StartAsync(),
            _mongo.StartAsync(),
            _rabbitMq.StartAsync());

        // Build configuration for test containers
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:PostgreSQL"] = PostgreSqlConnectionString,
                ["ConnectionStrings:MongoDB"] = MongoDbConnectionString,
                ["Messaging:Transport"] = "RabbitMQ",
                ["Messaging:RabbitMQ:Host"] = RabbitMqHost,
                ["Messaging:RabbitMQ:Port"] = RabbitMqPort.ToString(),
                ["Messaging:RabbitMQ:Username"] = "lozef",
                ["Messaging:RabbitMQ:Password"] = "lozef",
                ["Messaging:RabbitMQ:VirtualHost"] = "/",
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
                ["Messaging:Topology:Defaults:AlternateExchange"] = "catalog.alternate",
                ["Messaging:Topology:Defaults:DeliveryLimit"] = "10",
                ["Messaging:Topology:Exchanges:0:Name"] = "catalog.events",
                ["Messaging:Topology:Exchanges:0:Type"] = "direct",
                ["Messaging:Topology:Exchanges:0:Durable"] = "true",
                ["Messaging:Topology:Exchanges:1:Name"] = "catalog.dlx",
                ["Messaging:Topology:Exchanges:1:Type"] = "direct",
                ["Messaging:Topology:Exchanges:1:Durable"] = "true",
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
                ["Messaging:Topology:Stores:events:Collection"] = "event_documents",
                ["Messaging:Topology:Stores:handoff:Collection"] = "handoff_documents",
                ["Messaging:Topology:Handlers:0"] = "classify",
                ["Messaging:Topology:Handlers:1"] = "dispatch",
                ["Messaging:Topology:Handlers:2"] = "failures",
                ["AI:Mode"] = "Fixture",
                // Don't set JWT config - use Development header scheme
                ["Security:CursorSigningSecret"] = "test-cursor-secret",
                ["App:Role"] = "Api",
                ["App:RunWorkers"] = "false"
            }!)
            .Build();

        var services = new ServiceCollection();

        // Configure infrastructure with test containers
        services.AddCatalogInfrastructure(configuration);

        _serviceProvider = services.BuildServiceProvider();

        // Ensure database is created and migrations applied
        using var scope = _serviceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        await dbContext.Database.MigrateAsync();

        // Ensure seed data exists (in case migrations didn't apply seed data in test containers)
        await EnsureSeedDataAsync(dbContext);

        // Create WebApplicationFactory with test configuration
        _webAppFactory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
                builder.ConfigureAppConfiguration((context, config) =>
                {
                    // Clear existing sources and use only test configuration
                    config.Sources.Clear();
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["ConnectionStrings:PostgreSQL"] = PostgreSqlConnectionString,
                        ["ConnectionStrings:MongoDB"] = MongoDbConnectionString,
                        ["Messaging:Transport"] = "RabbitMQ",
                        ["Messaging:RabbitMQ:Host"] = RabbitMqHost,
                        ["Messaging:RabbitMQ:Port"] = RabbitMqPort.ToString(),
                        ["Messaging:RabbitMQ:Username"] = "lozef",
                        ["Messaging:RabbitMQ:Password"] = "lozef",
                        ["Messaging:RabbitMQ:VirtualHost"] = "/",
                        ["AI:Mode"] = "Fixture",
                        // Explicitly disable JWT by setting empty SigningKey
                        ["Security:Jwt:SigningKey"] = "",
                        ["Security:Jwt:Issuer"] = "lozef-catalog",
                        ["Security:Jwt:Audience"] = "lozef-catalog-api",
                        ["Security:CursorSigningSecret"] = "test-cursor-secret",
                        ["App:Role"] = "Api",
                        ["App:RunWorkers"] = "false"
                    }!);
                });
            });
    }

    public async Task DisposeAsync()
    {
        if (_webAppFactory is not null)
        {
            await _webAppFactory.DisposeAsync();
        }

        if (_serviceProvider is IAsyncDisposable asyncDisposable)
            await asyncDisposable.DisposeAsync();
        else if (_serviceProvider is IDisposable disposable)
            disposable.Dispose();

        await Task.WhenAll(
            _postgres.DisposeAsync().AsTask(),
            _mongo.DisposeAsync().AsTask(),
            _rabbitMq.DisposeAsync().AsTask());
    }

    private static async Task EnsureSeedDataAsync(CatalogDbContext dbContext)
    {
        const string supportDeptCode = "SUP";
        const string techCategoryCode = "TECH";
        var supportDeptId = new Guid("11111111-1111-1111-1111-111111111111");

        // Ensure Support department exists using raw SQL (entities have private constructors/setters)
        var deptExists = await dbContext.Database.SqlQueryRaw<int>(
            $"SELECT 1 FROM departments WHERE code = '{supportDeptCode}'").AnyAsync();
        if (!deptExists)
        {
            await dbContext.Database.ExecuteSqlRawAsync($"""
                INSERT INTO departments (id, code, name, active, version)
                VALUES ('{supportDeptId}', '{supportDeptCode}', 'Support', TRUE, 1)
                ON CONFLICT (code) DO NOTHING
            """);
        }

        // Ensure TECH category exists
        var catExists = await dbContext.Database.SqlQueryRaw<int>(
            $"SELECT 1 FROM categories WHERE code = '{techCategoryCode}'").AnyAsync();
        if (!catExists)
        {
            await dbContext.Database.ExecuteSqlRawAsync($"""
                INSERT INTO categories (code, name, description, department_id, enabled, version)
                VALUES ('{techCategoryCode}', 'Technical Issues', 'Technical support requests', '{supportDeptId}', TRUE, 1)
                ON CONFLICT (code) DO NOTHING
            """);
        }
    }
}

/// <summary>
/// Collection fixture for xUnit to share containers across test classes.
/// </summary>
[CollectionDefinition("IntegrationTests")]
public class IntegrationTestCollection : ICollectionFixture<IntegrationTestFixture> { }