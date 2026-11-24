using System.Text.Json.Serialization;

namespace LozefMessageCatalogService.Core.Domain.Entities;

/// <summary>
/// Configuration for the DLQ reprocess worker.
/// Singleton entity (id = 1) persisted in PostgreSQL.
/// </summary>
public sealed class DlqReprocessConfig
{
    public const int SingletonId = 1;

    public int Id { get; private set; } = SingletonId;
    
    public bool Enabled { get; private set; } = false;
    
    public int BatchSize { get; private set; } = 50;
    
    public int PollingIntervalSeconds { get; private set; } = 30;
    
    public IReadOnlyList<string>? OriginalQueues { get; private set; }
    
    public int MinAgeMinutes { get; private set; } = 0;
    
    public DateTime UpdatedAt { get; private set; } = DateTime.UtcNow;
    
    public string? UpdatedBy { get; private set; }

    private DlqReprocessConfig() { } // EF Core

    /// <summary>
    /// Creates a default configuration instance.
    /// </summary>
    public static DlqReprocessConfig CreateDefault() => new();

    /// <summary>
    /// Updates configuration with validation.
    /// </summary>
    public void Update(
        bool? enabled,
        int? batchSize,
        int? pollingIntervalSeconds,
        IReadOnlyList<string>? originalQueues,
        int? minAgeMinutes,
        string updatedBy)
    {
        if (enabled.HasValue) Enabled = enabled.Value;
        if (batchSize.HasValue) BatchSize = ValidateBatchSize(batchSize.Value);
        if (pollingIntervalSeconds.HasValue) PollingIntervalSeconds = ValidatePollingInterval(pollingIntervalSeconds.Value);
        if (originalQueues != null) OriginalQueues = originalQueues.Count == 0 ? null : originalQueues;
        if (minAgeMinutes.HasValue) MinAgeMinutes = ValidateMinAge(minAgeMinutes.Value);
        UpdatedAt = DateTime.UtcNow;
        UpdatedBy = updatedBy;
    }

    /// <summary>
    /// Determines if a message from the given original queue should be processed.
    /// </summary>
    public bool ShouldProcessQueue(string queueName)
        => OriginalQueues == null || OriginalQueues.Contains(queueName, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Determines if a message is old enough in the DLQ to be eligible for reprocessing.
    /// </summary>
    public bool IsMessageOldEnough(DateTime deathTime)
        => MinAgeMinutes == 0 || (DateTime.UtcNow - deathTime).TotalMinutes >= MinAgeMinutes;

    private static int ValidateBatchSize(int v) => v < 1 ? 1 : v > 1000 ? 1000 : v;
    
    private static int ValidatePollingInterval(int v) => v < 10 ? 10 : v > 3600 ? 3600 : v;
    
    private static int ValidateMinAge(int v) => v < 0 ? 0 : v > 10080 ? 10080 : v;
}

/// <summary>
/// Represents a message read from the DLQ with its metadata.
/// </summary>
public sealed record DlqMessage(
    ulong DeliveryTag,
    ReadOnlyMemory<byte> Body,
    DlqMessageProperties Properties,
    IReadOnlyDictionary<string, object> DeathHeaders);

/// <summary>
/// Message properties extracted from RabbitMQ message (decoupled from RabbitMQ.Client).
/// </summary>
public sealed record DlqMessageProperties(
    string? MessageId,
    string? CorrelationId,
    string? ContentType,
    string? ContentEncoding,
    byte? DeliveryMode,
    byte? Priority,
    AmqpTimestamp? Timestamp,
    string? Expiration,
    string? Type,
    string? UserId,
    string? AppId,
    string? ClusterId,
    IReadOnlyDictionary<string, object>? Headers);

/// <summary>
/// Lightweight wrapper for RabbitMQ AmqpTimestamp.
/// </summary>
public readonly struct AmqpTimestamp
{
    public long Value { get; }
    public DateTime UtcDateTime => DateTimeOffset.FromUnixTimeSeconds(Value).UtcDateTime;
    
    public AmqpTimestamp(long value) => Value = value;
    public static implicit operator AmqpTimestamp(long value) => new(value);
    public static implicit operator long(AmqpTimestamp timestamp) => timestamp.Value;
}

/// <summary>
/// Parsed information from the x-death header.
/// </summary>
public sealed record DeathInfo(
    string Queue,
    string Reason,
    DateTime Time,
    int Count);

/// <summary>
/// Audit log entry for a DLQ reprocess batch execution.
/// </summary>
public sealed class DlqReprocessAuditLog
{
    public Guid BatchId { get; private set; }
    public DateTime StartedAt { get; private set; }
    public DateTime? CompletedAt { get; private set; }
    public int TotalMessages { get; private set; }
    public Dictionary<string, int> MovedPerQueue { get; private set; } = new();
    public List<DlqReprocessError> Errors { get; private set; } = new();
    public Guid WorkerId { get; private set; }
    public DlqBatchStatus Status { get; private set; }

    private DlqReprocessAuditLog() { } // EF Core

    public static DlqReprocessAuditLog Start(Guid workerId) => new()
    {
        BatchId = Guid.NewGuid(),
        StartedAt = DateTime.UtcNow,
        WorkerId = workerId,
        Status = DlqBatchStatus.InProgress
    };

    public void RecordMessageMoved(string originalQueue)
        => MovedPerQueue[originalQueue] = MovedPerQueue.GetValueOrDefault(originalQueue) + 1;

    public void RecordError(string messageId, string queue, string error)
        => Errors.Add(new DlqReprocessError(messageId, queue, error));

    public void Complete(bool hasErrors)
    {
        CompletedAt = DateTime.UtcNow;
        TotalMessages = MovedPerQueue.Values.Sum() + Errors.Count;
        Status = hasErrors ? DlqBatchStatus.PartialFailure : DlqBatchStatus.Success;
    }

    public void Fail(Exception ex)
    {
        CompletedAt = DateTime.UtcNow;
        Status = DlqBatchStatus.Failed;
        Errors.Add(new DlqReprocessError("", "", ex.ToString()));
    }
}

public enum DlqBatchStatus
{
    InProgress,
    Success,
    PartialFailure,
    Failed
}

public sealed record DlqReprocessError(string MessageId, string Queue, string Error);