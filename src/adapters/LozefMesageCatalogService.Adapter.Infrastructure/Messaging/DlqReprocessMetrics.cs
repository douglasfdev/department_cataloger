using LozefMessageCatalogService.Core.Application.Ports;
using System.Diagnostics.Metrics;

namespace LozefMesageCatalogService.Adapter.Infrastructure.Messaging;

public sealed class DlqReprocessMetrics : IDlqReprocessMetrics
{
    private static readonly Meter Meter = new("LozefMessageCatalogService.DlqReprocess");

    private readonly Counter<long> _batchTotal;
    private readonly Counter<long> _messagesMoved;
    private readonly Histogram<double> _duration;
    private readonly Gauge<int> _batchSize;
    private readonly Counter<long> _lockContention;
    private readonly Counter<long> _configReload;

    public DlqReprocessMetrics()
    {
        _batchTotal = Meter.CreateCounter<long>("dlq_reprocess_batch_total", description: "Total number of batch executions completed");
        _messagesMoved = Meter.CreateCounter<long>("dlq_reprocess_messages_moved_total", description: "Messages processed per original queue and outcome");
        _duration = Meter.CreateHistogram<double>("dlq_reprocess_duration_seconds", unit: "s", description: "Batch execution duration in seconds");
        _batchSize = Meter.CreateGauge<int>("dlq_reprocess_batch_size", description: "Number of messages processed in the last batch");
        _lockContention = Meter.CreateCounter<long>("dlq_reprocess_lock_contention_total", description: "Number of times worker tried to acquire lock but another instance was processing");
        _configReload = Meter.CreateCounter<long>("dlq_reprocess_config_reload_total", description: "Configuration reload attempts");
    }

    public void RecordBatchCompleted(string status, int totalMoved, Dictionary<string, int> movedPerQueue)
    {
        _batchTotal.Add(1, new KeyValuePair<string, object?>("status", status));
        
        foreach (var kvp in movedPerQueue)
        {
            _messagesMoved.Add(kvp.Value, 
                new KeyValuePair<string, object?>("original_queue", kvp.Key),
                new KeyValuePair<string, object?>("status", "moved"));
        }
    }

    public void RecordMessageMoved(string originalQueue, string status)
    {
        _messagesMoved.Add(1,
            new KeyValuePair<string, object?>("original_queue", originalQueue),
            new KeyValuePair<string, object?>("status", status));
    }

    public void RecordDuration(double seconds)
    {
        _duration.Record(seconds);
    }

    public void RecordBatchSize(int size)
    {
        _batchSize.Record(size);
    }

    public void RecordLockContention()
    {
        _lockContention.Add(1);
    }

    public void RecordConfigReload(bool changed)
    {
        _configReload.Add(1, new KeyValuePair<string, object?>("changed", changed.ToString().ToLowerInvariant()));
    }
}