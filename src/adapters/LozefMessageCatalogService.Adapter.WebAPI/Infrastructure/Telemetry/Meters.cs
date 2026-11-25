using System.Diagnostics.Metrics;

namespace LozefMessageCatalogService.Adapter.WebAPI.Infrastructure.Telemetry;

/// <summary>
/// Centralized Meter for the WebAPI adapter.
/// </summary>
public static class Meters
{
    public const string Name = "LozefMessageCatalogService.WebAPI";
    public static readonly Meter Instance = new(Name, "1.0.0");

    // Contacts metrics
    public static readonly Counter<long> ContactsReceived = Instance.CreateCounter<long>(
        "contacts_received_total",
        description: "Total number of contacts received",
        unit: "{contact}");

    public static readonly Counter<long> ContactsClassified = Instance.CreateCounter<long>(
        "contacts_classified_total",
        description: "Total number of contacts classified",
        unit: "{contact}");

    // Processing attempt metrics
    public static readonly Counter<long> ProcessingAttempts = Instance.CreateCounter<long>(
        "processing_attempts_total",
        description: "Total number of processing attempts",
        unit: "{attempt}");

    public static readonly Counter<long> ProcessingRetries = Instance.CreateCounter<long>(
        "processing_retries_total",
        description: "Total number of processing retries",
        unit: "{retry}");

    // Duration metrics (histograms)
    public static readonly Histogram<double> ProcessingStageDuration = Instance.CreateHistogram<double>(
        "processing_stage_duration_seconds",
        description: "Duration of processing stages",
        unit: "s");

    public static readonly Histogram<double> AiClassificationDuration = Instance.CreateHistogram<double>(
        "ai_classification_duration_seconds",
        description: "Duration of AI classification",
        unit: "s");

    public static readonly Histogram<double> HandoffTransferDuration = Instance.CreateHistogram<double>(
        "handoff_transfer_duration_seconds",
        description: "Duration of handoff transfers",
        unit: "s");

    public static readonly Histogram<double> OutboxPublishDuration = Instance.CreateHistogram<double>(
        "outbox_publish_duration_seconds",
        description: "Duration of outbox publishes",
        unit: "s");

    public static readonly Histogram<double> OperationalRecordsObservationLatency = Instance.CreateHistogram<double>(
        "operational_records_observation_latency_seconds",
        description: "Latency of operational records observation queries",
        unit: "s");
}