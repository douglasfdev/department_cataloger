using LozefMesageCatalogService.Adapter.Infrastructure;
using LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MongoDB.Driver;
using Testcontainers.MongoDb;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;
using Wolverine;
using Xunit;

namespace LozefMessageCatalogService.IntegrationTests.Fixtures;

/// <summary>
/// Owns ephemeral PostgreSQL, MongoDB replica-set and RabbitMQ Testcontainers.
/// Random host ports and container-owned storage isolate tests from local/compose databases.
/// </summary>
public sealed class IntegrationTestFixture : IAsyncLifetime
{
    private IHost? _host;
    private IServiceProvider? _serviceProvider;
    private WebApplicationFactory<Program>? _webAppFactory;

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithImage("postgres:17.6-alpine")
        .WithDatabase("catalog").WithUsername("catalog").WithPassword("catalog")
        .Build();
    private readonly MongoDbContainer _mongo = new MongoDbBuilder()
        .WithImage("mongo:8.0.15")
        .WithReplicaSet("rs0")
        .Build();
    private readonly RabbitMqContainer _rabbit = new RabbitMqBuilder()
        .WithImage("rabbitmq:4.1.4-management-alpine")
        .WithUsername("catalog").WithPassword("catalog")
        .WithEnvironment("RABBITMQ_DEFAULT_VHOST", "catalog")
        .Build();

    public string PostgreSqlConnectionString => _postgres.GetConnectionString();

    public string MongoDbConnectionString => new MongoUrlBuilder(_mongo.GetConnectionString())
    {
        DatabaseName = "catalog",
        AuthenticationSource = "admin",
        DirectConnection = true
    }.ToString();

    public string RabbitMqConnectionString => _rabbit.GetConnectionString();

    public string RabbitMqHost => _rabbit.Hostname;

    public int RabbitMqPort => _rabbit.GetMappedPublicPort(5672);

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

    /// <summary>
    /// Cleans test data from PostgreSQL for test isolation.
    /// MongoDB documents are retained here; callers needing a clean Mongo collection
    /// must clean it explicitly within this fixture's owned database.
    /// </summary>
    public async Task CleanDatabasesAsync(CancellationToken ct = default)
    {
        using var scope = _serviceProvider!.CreateScope();

        // Clean PostgreSQL tables (in dependency order)
        var dbContext = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        var tables = new[]
        {
            "consumer_receipts",
            "transport_handoff_receipts",
            "department_work_items",
            "dispatches",
            "event_handoffs",
            "contacts",
            "processing_operations"
        };
        
        foreach (var table in tables)
        {
            try
            {
                await dbContext.Database.ExecuteSqlRawAsync($"TRUNCATE TABLE {table} RESTART IDENTITY CASCADE", ct);
            }
            catch
            {
                // Table might not exist or have dependencies, ignore
            }
        }
        
        // Re-seed reference data
        await EnsureSeedDataAsync(dbContext);
        await dbContext.SaveChangesAsync(ct);
    }

    public async Task InitializeAsync()
    {
        await Task.WhenAll(_postgres.StartAsync(), _mongo.StartAsync(), _rabbit.StartAsync());

        // All connection details come exclusively from containers owned by this fixture.
        var testConfig = BuildTestConfiguration(
            PostgreSqlConnectionString,
            MongoDbConnectionString,
            RabbitMqHost,
            RabbitMqPort);

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(testConfig)
            .Build();

        // Build and start Wolverine host so outbox/publisher works
        _host = new HostBuilder()
            .ConfigureServices(services =>
            {
                services.AddCatalogInfrastructure(configuration);
                services.Configure<WolverineOptions>(o => o.Durability.Mode = DurabilityMode.Solo);
            })
            .Build();

        await _host.StartAsync();

        _serviceProvider = _host.Services;

        // Ensure database is created and migrations applied
        using var scope = _serviceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        await dbContext.Database.MigrateAsync();

        // Ensure seed data exists (in case migrations didn't apply seed data)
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
                    config.AddInMemoryCollection(testConfig);
                });
            });
    }

    private static Dictionary<string, string?> BuildTestConfiguration(
        string pgConnectionString,
        string mongoConnectionString,
        string rabbitHost,
        int rabbitPort)
    {
        return new Dictionary<string, string?>
        {
            ["ConnectionStrings:PostgreSQL"] = pgConnectionString,
            ["ConnectionStrings:MongoDB"] = mongoConnectionString,
            ["Messaging:Transport"] = "RabbitMQ",
            ["Messaging:RabbitMQ:Host"] = rabbitHost,
            ["Messaging:RabbitMQ:Port"] = rabbitPort.ToString(),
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
            // Don't set JWT config - use Development header scheme
            ["Security:CursorSigningSecret"] = "test-cursor-secret",
            ["App:Role"] = "Api",
            ["App:RunWorkers"] = "false"
        };
    }

    public async Task DisposeAsync()
    {
        if (_webAppFactory is not null)
        {
            await _webAppFactory.DisposeAsync();
        }

        if (_host is not null)
        {
            await _host.StopAsync();
            _host.Dispose();
        }
        else if (_serviceProvider is IAsyncDisposable asyncDisposable)
            await asyncDisposable.DisposeAsync();
        else if (_serviceProvider is IDisposable disposable)
            disposable.Dispose();

        await Task.WhenAll(
            _rabbit.DisposeAsync().AsTask(),
            _mongo.DisposeAsync().AsTask(),
            _postgres.DisposeAsync().AsTask());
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
/// Collection fixture for xUnit to share the isolated stack across test classes.
/// </summary>
[CollectionDefinition("IntegrationTests")]
public class IntegrationTestCollection : ICollectionFixture<IntegrationTestFixture> { }