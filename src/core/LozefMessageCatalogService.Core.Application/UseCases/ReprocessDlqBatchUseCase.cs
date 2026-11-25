using System.Diagnostics;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Application.Telemetry;
using LozefMessageCatalogService.Core.Domain.Entities;
using Microsoft.Extensions.Logging;

namespace LozefMessageCatalogService.Core.Application.UseCases;

public sealed class ReprocessDlqBatchUseCase
{
    private readonly IDlqReprocessConfigPort _configPort;
    private readonly IDlqReprocessLockPort _lockPort;
    private readonly IDlqReprocessAuditPort _auditPort;
    private readonly IDlqMessageReaderPort _readerPort;
    private readonly IDlqMessageRepublisherPort _republisherPort;
    private readonly IDlqReprocessMetrics _metrics;
    private readonly ILogger<ReprocessDlqBatchUseCase> _logger;

    public ReprocessDlqBatchUseCase(
        IDlqReprocessConfigPort configPort,
        IDlqReprocessLockPort lockPort,
        IDlqReprocessAuditPort auditPort,
        IDlqMessageReaderPort readerPort,
        IDlqMessageRepublisherPort republisherPort,
        IDlqReprocessMetrics metrics,
        ILogger<ReprocessDlqBatchUseCase> logger)
    {
        _configPort = configPort;
        _lockPort = lockPort;
        _auditPort = auditPort;
        _readerPort = readerPort;
        _republisherPort = republisherPort;
        _metrics = metrics;
        _logger = logger;
    }

    public async Task ExecuteAsync(CancellationToken ct)
    {
        using var batchSpan = ActivitySources.Instance.StartActivity("dlq_reprocess_batch", ActivityKind.Internal);

        var config = await _configPort.GetConfigAsync(ct);
        if (!config.Enabled)
        {
            if (batchSpan?.IsAllDataRequested == true)
            {
                batchSpan.SetTag("dlq_reprocess.disabled", true);
            }
            _logger.LogDebug("DLQ reprocess worker is disabled");
            return;
        }

        // Try to acquire distributed lock
        var lockAcquired = await _lockPort.TryAcquireLockAsync(ct);
        if (!lockAcquired)
        {
            if (batchSpan?.IsAllDataRequested == true)
            {
                batchSpan.SetTag("dlq_reprocess.lock_contention", true);
            }
            _logger.LogDebug("Another instance is processing DLQ reprocess; skipping this iteration");
            _metrics.RecordLockContention();
            return;
        }

        var workerId = Guid.NewGuid();
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        DlqReprocessAuditLog? audit = null;
        try
        {
            // Start audit log
            audit = await _auditPort.StartAuditAsync(workerId, ct);

            if (batchSpan?.IsAllDataRequested == true)
            {
                batchSpan.SetTag("dlq_reprocess.batch_id", audit.BatchId.ToString());
                batchSpan.SetTag("dlq_reprocess.worker_id", workerId.ToString());
            }

            _logger.LogInformation("DLQ reprocess batch started: batch_id={BatchId}, worker_id={WorkerId}", 
                audit.BatchId, workerId);

            // Read batch from DLQ
            await using var batch = await _readerPort.ReadBatchAsync(
                config.BatchSize,
                config.OriginalQueues,
                config.MinAgeMinutes,
                ct);

            var messages = batch.Messages;
            _metrics.RecordBatchSize(messages.Count);

            if (batchSpan?.IsAllDataRequested == true)
            {
                batchSpan.SetTag("dlq_reprocess.messages_read", messages.Count);
            }

            if (messages.Count == 0)
            {
                _logger.LogDebug("No eligible messages in DLQ");
                audit.Complete(false);
                _metrics.RecordBatchCompleted("success", 0, new Dictionary<string, int>());
                await _auditPort.CompleteAuditAsync(audit, ct);
                return;
            }

            _logger.LogInformation("Processing {Count} messages from DLQ", messages.Count);

            var movedPerQueue = new Dictionary<string, int>();
            var errors = 0;

            foreach (var message in messages)
            {
                ct.ThrowIfCancellationRequested();

                var originalQueue = message.DeathHeaders.Keys.FirstOrDefault() ?? "unknown";
                
                var result = await _republisherPort.RepublishAsync(message, ct);
                if (result.Success)
                {
                    // Settlement must use the channel which delivered this message.
                    ct.ThrowIfCancellationRequested();
                    await batch.AcknowledgeAsync(message, ct);
                    movedPerQueue[originalQueue] = movedPerQueue.GetValueOrDefault(originalQueue) + 1;
                    audit.RecordMessageMoved(originalQueue);
                    _metrics.RecordMessageMoved(originalQueue, "moved");
                }
                else
                {
                    // Failed to republish - message stays in DLQ (will be retried next batch)
                    errors++;
                    audit.RecordError(message.Properties.MessageId ?? "unknown", originalQueue, result.Error ?? "Unknown error");
                    _metrics.RecordMessageMoved(originalQueue, "failed");
                    _logger.LogWarning("Failed to republish message {MessageId} to {Queue}: {Error}", 
                        message.Properties.MessageId, originalQueue, result.Error);
                }
            }

            stopwatch.Stop();
            var hasErrors = errors > 0;
            audit.Complete(hasErrors);
            
            var status = hasErrors ? "partial_failure" : "success";
            _metrics.RecordBatchCompleted(status, movedPerQueue.Values.Sum(), movedPerQueue);
            
            await _auditPort.CompleteAuditAsync(audit, ct);

            if (batchSpan?.IsAllDataRequested == true)
            {
                batchSpan.SetTag("dlq_reprocess.duration_ms", stopwatch.ElapsedMilliseconds);
                batchSpan.SetTag("dlq_reprocess.total_read", messages.Count);
                batchSpan.SetTag("dlq_reprocess.moved", movedPerQueue.Values.Sum());
                batchSpan.SetTag("dlq_reprocess.errors", errors);
                batchSpan.SetTag("dlq_reprocess.status", status);
            }

            _logger.LogInformation(
                "DLQ reprocess batch completed: batch_id={BatchId}, duration_ms={DurationMs}, total_read={TotalRead}, moved={Moved}, errors={Errors}, status={Status}",
                audit.BatchId, stopwatch.ElapsedMilliseconds, messages.Count, movedPerQueue.Values.Sum(), errors, status);
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            _logger.LogError(ex, "DLQ reprocess batch failed: batch_id={BatchId}", audit?.BatchId);
            
            if (batchSpan?.IsAllDataRequested == true)
            {
                batchSpan.SetTag("dlq_reprocess.failed", true);
                batchSpan.SetTag("dlq_reprocess.error", ex.Message);
            }
            
            if (audit != null)
            {
                audit.Fail(ex);
                await _auditPort.CompleteAuditAsync(audit, ct);
            }
            
            _metrics.RecordBatchCompleted("failed", 0, new Dictionary<string, int>());
            throw;
        }
        finally
        {
            await _lockPort.ReleaseLockAsync(ct);
        }
    }
}