using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Domain.Entities;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace LozefMesageCatalogService.Adapter.Infrastructure.Messaging;

public sealed class DlqMessageRepublisher : IDlqMessageRepublisherPort
{
    private readonly IRabbitMqConnectionFactory _connectionFactory;
    private readonly ILogger<DlqMessageRepublisher> _logger;

    public DlqMessageRepublisher(IRabbitMqConnectionFactory connectionFactory, ILogger<DlqMessageRepublisher> logger)
    {
        _connectionFactory = connectionFactory;
        _logger = logger;
    }

    public async Task<RepublishResult> RepublishAsync(DlqMessage message, CancellationToken ct)
    {
        try
        {
            var originalQueue = message.DeathHeaders.Keys.FirstOrDefault();
            if (string.IsNullOrEmpty(originalQueue))
            {
                return new RepublishResult(false, "No original queue found in x-death header");
            }

            var connection = await _connectionFactory.CreateConnectionAsync(ct);
            // RabbitMQ.Client 7.2.2 tracks confirms and faults BasicPublishAsync on nack/return.
            await using var channel = await connection.CreateChannelAsync(
                new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true), ct);

            var props = new BasicProperties();
            CopyProperties(message.Properties, props);
            // x-death is broker-owned history. Preserve every raw entry and custom field.
            props.Headers = message.Properties.Headers?.ToDictionary(p => p.Key, p => (object?)p.Value);

            // Ensure the original queue exists (declare passively to verify)
            try
            {
                await channel.QueueDeclarePassiveAsync(originalQueue, cancellationToken: ct);
            }
            catch (RabbitMQ.Client.Exceptions.OperationInterruptedException ex) 
                when (ex.ShutdownReason?.ReplyCode == 404)
            {
                return new RepublishResult(false, $"Original queue '{originalQueue}' does not exist");
            }

            // Await the broker confirmation, not a quiet interval without basic.return.

            // Publish to the original queue (direct exchange, routing key = queue name)
            await channel.BasicPublishAsync(
                exchange: "",
                routingKey: originalQueue,
                mandatory: true,
                basicProperties: props,
                body: message.Body,
                cancellationToken: ct);

            ct.ThrowIfCancellationRequested();

            _logger.LogDebug("Republished message {MessageId} to queue {Queue}", message.Properties.MessageId, originalQueue);
            return new RepublishResult(true, null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error republishing message {MessageId}", message.Properties.MessageId);
            return new RepublishResult(false, ex.Message);
        }
    }

    private void CopyProperties(DlqMessageProperties source, BasicProperties target)
    {
        if (!string.IsNullOrEmpty(source.MessageId)) target.MessageId = source.MessageId;
        if (!string.IsNullOrEmpty(source.CorrelationId)) target.CorrelationId = source.CorrelationId;
        if (!string.IsNullOrEmpty(source.ContentType)) target.ContentType = source.ContentType;
        if (!string.IsNullOrEmpty(source.ContentEncoding)) target.ContentEncoding = source.ContentEncoding;
        if (source.DeliveryMode.HasValue) target.DeliveryMode = (DeliveryModes)source.DeliveryMode.Value;
        if (source.Priority.HasValue) target.Priority = source.Priority.Value;
        if (source.Timestamp.HasValue) target.Timestamp = new RabbitMQ.Client.AmqpTimestamp(source.Timestamp.Value.Value);
        if (!string.IsNullOrEmpty(source.Expiration)) target.Expiration = source.Expiration;
        if (!string.IsNullOrEmpty(source.Type)) target.Type = source.Type;
        if (!string.IsNullOrEmpty(source.UserId)) target.UserId = source.UserId;
        if (!string.IsNullOrEmpty(source.AppId)) target.AppId = source.AppId;
        if (!string.IsNullOrEmpty(source.ClusterId)) target.ClusterId = source.ClusterId;
        
        // Headers are copied separately without rewriting broker history.
    }
}