using System.Text;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Domain.Entities;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using AmqpTimestamp = RabbitMQ.Client.AmqpTimestamp;
using DomainAmqpTimestamp = LozefMessageCatalogService.Core.Domain.Entities.AmqpTimestamp;

namespace LozefMesageCatalogService.Adapter.Infrastructure.Messaging;

public sealed class DlqMessageReader : IDlqMessageReaderPort
{
    private readonly IRabbitMqConnectionFactory _connectionFactory;
    private readonly ILogger<DlqMessageReader> _logger;
    private const string DlqQueueName = "catalog.dlq";

    public DlqMessageReader(IRabbitMqConnectionFactory connectionFactory, ILogger<DlqMessageReader> logger)
    {
        _connectionFactory = connectionFactory;
        _logger = logger;
    }

    public async Task<IDlqMessageBatch> ReadBatchAsync(
        int batchSize,
        IReadOnlyList<string>? allowedQueues,
        int minAgeMinutes,
        CancellationToken ct)
    {
        var messages = new List<DlqMessage>();

        var connection = await _connectionFactory.CreateConnectionAsync(ct);
        var channel = await connection.CreateChannelAsync(cancellationToken: ct);
        try
        {
            // BasicGet is explicitly bounded; prefetch does not limit BasicGet deliveries.
            for (int i = 0; i < batchSize; i++)
            {
                ct.ThrowIfCancellationRequested();

                var result = await channel.BasicGetAsync(DlqQueueName, autoAck: false, ct);
                if (result == null)
                {
                    // No more messages in queue
                    break;
                }

                var dlqMessage = ParseDlqMessage(result);
                if (dlqMessage == null)
                {
                    _logger.LogWarning("Preserving malformed DLQ message with delivery tag {DeliveryTag}", result.DeliveryTag);
                    // Leave outstanding until disposal, avoiding repeated reads within this batch.
                    continue;
                }

                // Filter by allowed queues - DeathHeaders is Dictionary<string, object> where value is DeathInfo
                var firstDeathEntry = dlqMessage.DeathHeaders.First();
                var firstDeath = (DeathInfo)firstDeathEntry.Value;

                if (allowedQueues != null && !allowedQueues.Contains(firstDeath.Queue, StringComparer.OrdinalIgnoreCase))
                {
                    _logger.LogDebug("Skipping message {MessageId} from queue {Queue} (not in allowed queues)",
                        dlqMessage.Properties.MessageId, firstDeath.Queue);
                    // Requeued when the batch's receiving channel is disposed.
                    continue;
                }

                // Filter by min age
                if (minAgeMinutes > 0)
                {
                    var deathTime = firstDeath.Time;
                    if ((DateTime.UtcNow - deathTime).TotalMinutes < minAgeMinutes)
                    {
                        _logger.LogDebug("Skipping message {MessageId} (age {AgeMinutes}min < {MinAgeMinutes}min)",
                            dlqMessage.Properties.MessageId, (DateTime.UtcNow - deathTime).TotalMinutes, minAgeMinutes);
                        // Requeued when the batch's receiving channel is disposed.
                        continue;
                    }
                }

                messages.Add(dlqMessage);
            }

            _logger.LogDebug("Read {Count} messages from DLQ (batchSize={BatchSize})", messages.Count, batchSize);
            return new MessageBatch(channel, messages);
        }
        catch
        {
            await channel.DisposeAsync();
            throw;
        }
    }

    private sealed class MessageBatch(IChannel channel, IReadOnlyList<DlqMessage> messages) : IDlqMessageBatch
    {
        private readonly HashSet<DlqMessage> _outstanding = new(messages, ReferenceEqualityComparer.Instance);
        private bool _disposed;
        public IReadOnlyList<DlqMessage> Messages { get; } = messages;

        public async Task AcknowledgeAsync(DlqMessage message, CancellationToken ct)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ct.ThrowIfCancellationRequested();
            if (!_outstanding.Contains(message))
                throw new InvalidOperationException("Message is not outstanding in this batch.");
            await channel.BasicAckAsync(message.DeliveryTag, multiple: false, cancellationToken: ct);
            _outstanding.Remove(message);
        }

        public async ValueTask DisposeAsync()
        {
            if (_disposed) return;
            _disposed = true;
            await channel.DisposeAsync();
        }
    }

    private static string ReadText(object? value) => value switch
    {
        byte[] bytes => Encoding.UTF8.GetString(bytes),
        string text => text,
        _ => ""
    };

    private DlqMessage? ParseDlqMessage(BasicGetResult result)
    {
        try
        {
            var props = result.BasicProperties;
            var headers = props.Headers ?? new Dictionary<string, object?>();

            // Parse x-death header
            var deathHeaders = new List<DeathInfo>();
            if (headers.TryGetValue("x-death", out var deathObj) && deathObj is IEnumerable<object> deathArray)
            {
                foreach (var item in deathArray)
                {
                    if (item is IDictionary<string, object> deathDictItem)
                    {
                        var queue = deathDictItem.TryGetValue("queue", out var q) ? ReadText(q) : "";
                        var reason = deathDictItem.TryGetValue("reason", out var r) ? ReadText(r) : "";
                        if (string.IsNullOrWhiteSpace(queue)) return null;
                        var time = deathDictItem.TryGetValue("time", out var t) ? t : null;
                        var count = deathDictItem.TryGetValue("count", out var c) ? c : null;

                        DateTime deathTime = DateTime.MinValue;
                        if (time is AmqpTimestamp amqpTime)
                            deathTime = DateTimeOffset.FromUnixTimeSeconds(amqpTime.UnixTime).UtcDateTime;
                        else if (time is long unixTime)
                            deathTime = DateTimeOffset.FromUnixTimeSeconds(unixTime).UtcDateTime;
                        else if (time is DateTime dt)
                            deathTime = dt;

                        int deathCount = 0;
                        if (count is long cLong)
                            deathCount = (int)cLong;
                        else if (count is int cInt)
                            deathCount = cInt;

                        deathHeaders.Add(new DeathInfo(queue, reason, deathTime, deathCount));
                    }
                }
            }

            if (deathHeaders.Count == 0)
            {
                _logger.LogWarning("Message {MessageId} has no x-death header", props.MessageId);
                return null;
            }

            // Create a dictionary for quick access (using first death entry for filtering)
            var deathDict = deathHeaders.GroupBy(d => d.Queue)
                .ToDictionary(g => g.Key, g => (object)g.First());

            // Convert RabbitMQ properties to domain properties
            // DeliveryMode in RabbitMQ.Client 7.x is DeliveryModes enum - just cast the byte value
            byte? deliveryMode = props.DeliveryMode != default ? (byte)props.DeliveryMode : null;

            // Timestamp in RabbitMQ.Client 7.x is AmqpTimestamp struct with UnixTime property
            DomainAmqpTimestamp? timestamp = null;
            if (props.IsTimestampPresent())
            {
                timestamp = new DomainAmqpTimestamp(props.Timestamp.UnixTime);
            }

            // Convert headers to non-nullable dictionary
            var nonNullableHeaders = headers.Count > 0
                ? new Dictionary<string, object>(headers.ToDictionary(kvp => kvp.Key, kvp => kvp.Value!))
                : null;

            var messageProps = new DlqMessageProperties(
                props.MessageId,
                props.CorrelationId,
                props.ContentType,
                props.ContentEncoding,
                deliveryMode,
                props.Priority,
                timestamp,
                props.Expiration,
                props.Type,
                props.UserId,
                props.AppId,
                props.ClusterId,
                nonNullableHeaders);

            return new DlqMessage(
                result.DeliveryTag,
                result.Body.ToArray(),
                messageProps,
                deathDict);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error parsing DLQ message with delivery tag {DeliveryTag}", result.DeliveryTag);
            return null;
        }
    }
}