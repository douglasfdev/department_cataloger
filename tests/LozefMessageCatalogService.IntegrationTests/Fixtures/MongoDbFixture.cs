using Testcontainers.MongoDb;
using Xunit;

namespace LozefMessageCatalogService.IntegrationTests.Fixtures;

/// <summary>
/// MongoDB Testcontainer fixture for integration tests.
/// </summary>
public sealed class MongoDbFixture : IAsyncLifetime
{
    private readonly MongoDbContainer _container;

    public MongoDbFixture()
    {
        _container = new MongoDbBuilder()
            .WithImage("mongo:7-jammy")
            .WithPortBinding(27017, true)
            .Build();
    }

    public string ConnectionString => _container.GetConnectionString();

    public async Task InitializeAsync() => await _container.StartAsync();

    public async Task DisposeAsync() => await _container.DisposeAsync();
}