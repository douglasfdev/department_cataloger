using LozefMessageCatalogService.Core.Domain.Entities;

namespace LozefMessageCatalogService.Core.Application.Ports;

/// <summary>
/// Port for reading and updating DLQ reprocess configuration.
/// </summary>
public interface IDlqReprocessConfigPort
{
    Task<DlqReprocessConfig> GetConfigAsync(CancellationToken ct);
    Task UpdateConfigAsync(Action<DlqReprocessConfig> update, CancellationToken ct);
}

/// <summary>
/// Port for managing DLQ reprocess audit logs.
/// </summary>
public interface IDlqReprocessAuditPort
{
    Task<DlqReprocessAuditLog> StartAuditAsync(Guid workerId, CancellationToken ct);
    Task CompleteAuditAsync(DlqReprocessAuditLog audit, CancellationToken ct);
}

/// <summary>
/// Port for reading messages from the DLQ.
/// </summary>
public interface IDlqMessageReaderPort
{
    Task<IDlqMessageBatch> ReadBatchAsync(int batchSize, IReadOnlyList<string>? allowedQueues, int minAgeMinutes, CancellationToken ct);
}

/// <summary>
/// Owns the receiving channel until processing ends. Disposal requeues all unacknowledged
/// deliveries. Acknowledge only after a confirmed successful republish; never share across batches.
/// </summary>
public interface IDlqMessageBatch : IAsyncDisposable
{
    IReadOnlyList<DlqMessage> Messages { get; }
    Task AcknowledgeAsync(DlqMessage message, CancellationToken ct);
}

/// <summary>
/// Result of republishing a message to its original queue.
/// </summary>
public sealed record RepublishResult(bool Success, string? Error);

/// <summary>
/// Port for republishing messages to their original queues.
/// </summary>
public interface IDlqMessageRepublisherPort
{
    Task<RepublishResult> RepublishAsync(DlqMessage message, CancellationToken ct);
}

/// <summary>
/// Port for distributed locking to ensure only one worker instance processes at a time.
/// </summary>
public interface IDlqReprocessLockPort
{
    Task<bool> TryAcquireLockAsync(CancellationToken ct);
    Task ReleaseLockAsync(CancellationToken ct);
}

/// <summary>
/// Port for recording DLQ reprocess metrics.
/// </summary>
public interface IDlqReprocessMetrics
{
    void RecordBatchCompleted(string status, int totalMoved, Dictionary<string, int> movedPerQueue);
    void RecordMessageMoved(string originalQueue, string status);
    void RecordDuration(double seconds);
    void RecordBatchSize(int size);
    void RecordLockContention();
    void RecordConfigReload(bool changed);
}