using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using LozefMesageCatalogService.Adapter.Infrastructure.Configuration;

namespace LozefMesageCatalogService.Adapter.Infrastructure.Messaging;

/// <summary>
/// Factory for creating raw RabbitMQ connections for DLQ operations.
/// Separate from Wolverine's managed connection pool.
/// </summary>
public interface IRabbitMqConnectionFactory
{
    Task<IConnection> CreateConnectionAsync(CancellationToken ct = default);
}

public sealed class RabbitMqConnectionFactory : IRabbitMqConnectionFactory, IAsyncDisposable
{
    private readonly IOptions<MessagingOptions> _options;
    private readonly ILogger<RabbitMqConnectionFactory> _logger;
    private IConnection? _connection;
    private readonly SemaphoreSlim _connectionLock = new(1, 1);

    public RabbitMqConnectionFactory(IOptions<MessagingOptions> options, ILogger<RabbitMqConnectionFactory> logger)
    {
        _options = options;
        _logger = logger;
    }

    public async Task<IConnection> CreateConnectionAsync(CancellationToken ct = default)
    {
        await _connectionLock.WaitAsync(ct);
        try
        {
            if (_connection != null && _connection.IsOpen)
            {
                return _connection;
            }

            var rmq = _options.Value.RabbitMQ;
            var factory = new ConnectionFactory
            {
                HostName = rmq.Host,
                Port = rmq.Port,
                UserName = rmq.Username,
                Password = rmq.Password,
                VirtualHost = rmq.VirtualHost,
                AutomaticRecoveryEnabled = true,
                NetworkRecoveryInterval = TimeSpan.FromSeconds(10),
                TopologyRecoveryEnabled = true,
            };

            _connection = await factory.CreateConnectionAsync(ct);
            _logger.LogInformation("Created RabbitMQ connection for DLQ operations to {Host}:{Port}", rmq.Host, rmq.Port);
            return _connection;
        }
        finally
        {
            _connectionLock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _connectionLock.WaitAsync();
        try
        {
            if (_connection != null)
            {
                await _connection.CloseAsync();
                _connection.Dispose();
                _connection = null;
            }
        }
        finally
        {
            _connectionLock.Release();
            _connectionLock.Dispose();
        }
    }
}