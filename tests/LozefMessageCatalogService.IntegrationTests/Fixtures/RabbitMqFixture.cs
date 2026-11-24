using Testcontainers.RabbitMq;
using Xunit;

namespace LozefMessageCatalogService.IntegrationTests.Fixtures;

/// <summary>
/// RabbitMQ Testcontainer fixture for integration tests.
/// </summary>
public sealed class RabbitMqFixture : IAsyncLifetime
{
    private readonly RabbitMqContainer _container;

    public RabbitMqFixture()
    {
        _container = new RabbitMqBuilder()
            .WithImage("rabbitmq:3.13-management-alpine")
            .WithPortBinding(5672, true)
            .WithPortBinding(15672, true)
            .WithUsername("catalog")
            .WithPassword("catalog")
            .Build();
    }

    public string ConnectionString => _container.GetConnectionString();

    public string Host => _container.Hostname;

    public int Port => _container.GetMappedPublicPort(5672);

    public async Task InitializeAsync() => await _container.StartAsync();

    public async Task DisposeAsync() => await _container.DisposeAsync();
}