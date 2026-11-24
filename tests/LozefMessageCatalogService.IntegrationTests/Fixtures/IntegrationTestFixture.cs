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