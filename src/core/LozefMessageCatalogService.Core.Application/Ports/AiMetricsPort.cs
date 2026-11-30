using System.Text.Json;

namespace LozefMessageCatalogService.Core.Application.Ports;

/// <summary>
/// AI Classification Result (structured, from AiAnalysisJson).
/// </summary>
public sealed record AiClassificationResult(
    bool NeedsReview,
    string? CategoryCode,
    Guid? ProblemId,
    int? Priority,  // JSON stores enum as integer
    string? Subject,
    string ReasonCode,
    string? ReviewReason,
    double Confidence,
    string CatalogVersion)
{
    public static AiClassificationResult? TryParse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
            return JsonSerializer.Deserialize<AiClassificationResult>(json, options);
        }
        catch { return null; }
    }
    
    /// <summary>
    /// Gets priority as string for display/metrics.
    /// </summary>
    public string PriorityString => Priority switch
    {
        0 => "Low",
        1 => "Normal",
        2 => "High",
        3 => "Urgent",
        _ => "Normal"
    };
};

/// <summary>
/// Aggregate metrics for AI classification efficiency.
/// </summary>
public sealed record AiClassificationMetrics(
    DateTime From,
    DateTime To,
    long TotalContacts,
    long ClassifiedContacts,
    long AutoRoutedContacts,
    long ReviewContacts,
    long CatalogGapContacts,
    // By department
    Dictionary<string, long> ContactsByDepartment,
    Dictionary<string, long> AutoRoutedByDepartment,
    Dictionary<string, long> ReviewByDepartment,
    // By reason code
    Dictionary<string, long> ReasonCodeBreakdown,
    // Confidence distribution
    ConfidenceDistribution ConfidenceDistribution,
    // Average time to classify (seconds)
    double AverageClassificationTimeSeconds,
    // Catalog version used
    Dictionary<string, long> ContactsByCatalogVersion);

/// <summary>
/// Confidence distribution buckets.
/// </summary>
public sealed record ConfidenceDistribution(
    long Count0_50,
    long Count50_65,
    long Count65_80,
    long Count80_90,
    long Count90_100);

/// <summary>
/// Port for querying AI classification metrics.
/// </summary>
public interface IAiMetricsQuery
{
    /// <summary>
    /// Gets AI classification metrics for a time window.
    /// </summary>
    Task<AiClassificationMetrics> GetAsync(DateTime from, DateTime to, CancellationToken ct = default);
}