using LozefMessageCatalogService.Core.Domain.Contacts;

namespace LozefMessageCatalogService.Adapter.WebAPI.Contracts;

public sealed record ReceiveContactRequest(string Channel, string SourceMessageId, string Content);

public sealed record ReceiveContactResponse(Guid Id, string Status, DateTime ReceivedAt);

public sealed record ClassificationResponse(
    string Category,
    string Priority,
    string Assunto,
    DateTime DateTime,
    DateTime? ClassifiedAt,
    string? Source);

public sealed record ContactDetailsResponse(
    Guid Id,
    string Content,
    DateTime ReceivedAt,
    string Status,
    ulong Version,
    ClassificationResponse? Classification,
    Guid? Department,
    string? FailureCode);

public sealed record CatalogListItemResponse(
    Guid Id,
    Guid? DepartmentId,
    string? Category,
    string? Priority,
    string? Subject,
    string Status,
    DateTime ReceivedAt);

public sealed record CatalogPageResponse(IReadOnlyList<CatalogListItemResponse> Items, string? NextCursor);

public sealed record HistoryItemResponse(Guid EventId, string Type, ulong Sequence, DateTime OccurredAt, object? Details);

public sealed record HistoryPageResponse(
    IReadOnlyList<HistoryItemResponse> Items,
    string? NextCursor,
    bool HistoryPending);

public sealed record WorkItemResponse(
    Guid DispatchId,
    Guid ContactId,
    DateTime AvailableAt,
    ClassificationResponse? Classification,
    bool Read);

public sealed record WorkItemsPageResponse(IReadOnlyList<WorkItemResponse> Items, string? NextCursor);

public sealed record ReviewContactRequest(
    Guid OperationId,
    string Category,
    string Priority,
    string Subject,
    string Justification);

public sealed record ReviewContactResponse(Guid Id, string Status, ulong Version);

public sealed record ReprocessContactRequest(Guid OperationId, string Justification);

public sealed record ReprocessContactResponse(Guid Id, Guid OperationId, string Status);

// Catalog snapshot responses
public sealed record CatalogSnapshotResponse(
    Guid RevisionId,
    string CatalogVersion,
    DateTime PublishedAt,
    IReadOnlyList<CategorySnapshotResponse> Categories,
    IReadOnlyList<DepartmentSnapshotResponse> Departments)
{
    public static CatalogSnapshotResponse FromSnapshot(LozefMessageCatalogService.Core.Application.Ports.CatalogSnapshot snapshot)
    {
        return new CatalogSnapshotResponse(
            snapshot.RevisionId,
            snapshot.CatalogVersion,
            snapshot.PublishedAt,
            snapshot.Categories.Select(CategorySnapshotResponse.FromCategory).ToList(),
            snapshot.Departments.Select(DepartmentSnapshotResponse.FromDepartment).ToList());
    }
}

public sealed record CategorySnapshotResponse(
    string Code,
    string Name,
    string? Description,
    Guid DepartmentId,
    string DepartmentCode,
    string DepartmentName,
    bool Enabled,
    IReadOnlyList<ProblemSnapshotResponse> Problems)
{
    public static CategorySnapshotResponse FromCategory(LozefMessageCatalogService.Core.Application.Ports.CategorySnapshot c)
    {
        return new CategorySnapshotResponse(
            c.Code,
            c.Name,
            c.Description,
            c.DepartmentId,
            c.DepartmentCode,
            c.DepartmentName,
            c.Enabled,
            c.Problems.Select(ProblemSnapshotResponse.FromProblem).ToList());
    }
}

public sealed record ProblemSnapshotResponse(
    Guid ProblemId,
    string CategoryCode,
    string Name,
    string? Description,
    IReadOnlyList<string> Synonyms,
    IReadOnlyList<string> PositiveExamples,
    IReadOnlyList<string> NegativeExamples,
    IReadOnlyList<string> Inclusions,
    IReadOnlyList<string> Exclusions,
    IReadOnlyList<string> ProductScopes,
    int DisplayOrder,
    bool Enabled)
{
    public static ProblemSnapshotResponse FromProblem(LozefMessageCatalogService.Core.Application.Ports.ProblemSnapshot p)
    {
        return new ProblemSnapshotResponse(
            p.ProblemId,
            p.CategoryCode,
            p.Name,
            p.Description,
            p.Synonyms,
            p.PositiveExamples,
            p.NegativeExamples,
            p.Inclusions,
            p.Exclusions,
            p.ProductScopes,
            p.DisplayOrder,
            p.Enabled);
    }
}

public sealed record DepartmentSnapshotResponse(
    Guid Id,
    string Code,
    string Name,
    bool Active)
{
    public static DepartmentSnapshotResponse FromDepartment(LozefMessageCatalogService.Core.Application.Ports.DepartmentSnapshot d)
    {
        return new DepartmentSnapshotResponse(d.Id, d.Code, d.Name, d.Active);
    }
}

// Department dashboard responses (problems grouped by department, ordered by priority)
public sealed record DepartmentsWithProblemsResponse(
    IReadOnlyList<DepartmentWithProblemsResponse> Departments);

public sealed record DepartmentWithProblemsResponse(
    Guid Id,
    string Code,
    string Name,
    IReadOnlyList<CategorySummaryResponse> Categories,
    IReadOnlyList<ProblemSummaryResponse> Problems);

public sealed record CategorySummaryResponse(
    string Code,
    string Name,
    string? Description,
    Guid DepartmentId,
    string DepartmentCode,
    string DepartmentName,
    bool Enabled);

public sealed record ProblemSummaryResponse(
    Guid ProblemId,
    string CategoryCode,
    string Name,
    string? Description,
    int DisplayOrder,
    IReadOnlyList<string> Synonyms,
    IReadOnlyList<string> PositiveExamples,
    IReadOnlyList<string> NegativeExamples,
    IReadOnlyList<string> Inclusions,
    IReadOnlyList<string> Exclusions,
    IReadOnlyList<string> ProductScopes);

// AI Classification Metrics responses
public sealed record AiClassificationMetricsResponse(
    DateTime From,
    DateTime To,
    long TotalContacts,
    long ClassifiedContacts,
    long AutoRoutedContacts,
    long ReviewContacts,
    long CatalogGapContacts,
    double AutoRouteRate,
    double ReviewRate,
    double CatalogGapRate,
    IReadOnlyList<DepartmentMetricsResponse> ByDepartment,
    IReadOnlyList<ReasonCodeMetricsResponse> ByReasonCode,
    ConfidenceDistributionResponse ConfidenceDistribution,
    double AverageClassificationTimeSeconds,
    IReadOnlyList<CatalogVersionMetricsResponse> ByCatalogVersion)
{
    public static AiClassificationMetricsResponse FromMetrics(LozefMessageCatalogService.Core.Application.Ports.AiClassificationMetrics m)
    {
        var byDept = m.ContactsByDepartment
            .Select(kvp => new DepartmentMetricsResponse(
                kvp.Key,
                m.ContactsByDepartment.GetValueOrDefault(kvp.Key, 0),
                m.AutoRoutedByDepartment.GetValueOrDefault(kvp.Key, 0),
                m.ReviewByDepartment.GetValueOrDefault(kvp.Key, 0),
                m.ContactsByDepartment.GetValueOrDefault(kvp.Key, 0) > 0
                    ? (double)m.AutoRoutedByDepartment.GetValueOrDefault(kvp.Key, 0) / m.ContactsByDepartment[kvp.Key]
                    : 0))
            .OrderByDescending(x => x.TotalContacts)
            .ToList();

        var byReason = m.ReasonCodeBreakdown
            .Select(kvp => new ReasonCodeMetricsResponse(kvp.Key, kvp.Value))
            .OrderByDescending(x => x.Count)
            .ToList();

        var byCatalog = m.ContactsByCatalogVersion
            .Select(kvp => new CatalogVersionMetricsResponse(kvp.Key, kvp.Value))
            .OrderByDescending(x => x.Count)
            .ToList();

        return new AiClassificationMetricsResponse(
            m.From, m.To,
            m.TotalContacts,
            m.ClassifiedContacts,
            m.AutoRoutedContacts,
            m.ReviewContacts,
            m.CatalogGapContacts,
            m.ClassifiedContacts > 0 ? (double)m.AutoRoutedContacts / m.ClassifiedContacts : 0,
            m.ClassifiedContacts > 0 ? (double)m.ReviewContacts / m.ClassifiedContacts : 0,
            m.ClassifiedContacts > 0 ? (double)m.CatalogGapContacts / m.ClassifiedContacts : 0,
            byDept,
            byReason,
            new ConfidenceDistributionResponse(
                m.ConfidenceDistribution.Count0_50,
                m.ConfidenceDistribution.Count50_65,
                m.ConfidenceDistribution.Count65_80,
                m.ConfidenceDistribution.Count80_90,
                m.ConfidenceDistribution.Count90_100),
            m.AverageClassificationTimeSeconds,
            byCatalog);
    }
}

public sealed record DepartmentMetricsResponse(
    string DepartmentCode,
    long TotalContacts,
    long AutoRouted,
    long ReviewRequired,
    double AutoRouteRate);

public sealed record ReasonCodeMetricsResponse(
    string ReasonCode,
    long Count);

public sealed record ConfidenceDistributionResponse(
    long Count0_50,
    long Count50_65,
    long Count65_80,
    long Count80_90,
    long Count90_100);

public sealed record CatalogVersionMetricsResponse(
    string CatalogVersion,
    long Count);

// Lightweight summary for dashboard cards
public sealed record AiClassificationSummaryResponse(
    long TotalContacts,
    long ClassifiedContacts,
    long AutoRoutedContacts,
    long ReviewContacts,
    long CatalogGapContacts,
    double AutoRouteRate,
    double ReviewRate,
    double AverageClassificationTimeSeconds,
    IReadOnlyList<DepartmentMetricsResponse> TopDepartments,
    IReadOnlyList<ReasonCodeMetricsResponse> TopReasonCodes)
{
    public static AiClassificationSummaryResponse FromMetrics(LozefMessageCatalogService.Core.Application.Ports.AiClassificationMetrics m)
    {
        var topDepts = m.ContactsByDepartment
            .OrderByDescending(kvp => kvp.Value)
            .Take(5)
            .Select(kvp => new DepartmentMetricsResponse(
                kvp.Key,
                m.ContactsByDepartment.GetValueOrDefault(kvp.Key, 0),
                m.AutoRoutedByDepartment.GetValueOrDefault(kvp.Key, 0),
                m.ReviewByDepartment.GetValueOrDefault(kvp.Key, 0),
                m.ContactsByDepartment.GetValueOrDefault(kvp.Key, 0) > 0
                    ? (double)m.AutoRoutedByDepartment.GetValueOrDefault(kvp.Key, 0) / m.ContactsByDepartment[kvp.Key]
                    : 0))
            .ToList();

        var topReasons = m.ReasonCodeBreakdown
            .OrderByDescending(kvp => kvp.Value)
            .Take(5)
            .Select(kvp => new ReasonCodeMetricsResponse(kvp.Key, kvp.Value))
            .ToList();

        return new AiClassificationSummaryResponse(
            m.TotalContacts,
            m.ClassifiedContacts,
            m.AutoRoutedContacts,
            m.ReviewContacts,
            m.CatalogGapContacts,
            m.ClassifiedContacts > 0 ? (double)m.AutoRoutedContacts / m.ClassifiedContacts : 0,
            m.ClassifiedContacts > 0 ? (double)m.ReviewContacts / m.ClassifiedContacts : 0,
            m.AverageClassificationTimeSeconds,
            topDepts,
            topReasons);
    }
}

internal static class ApiMapping
{
    public static string ToWire(this ContactStatus status) => status switch
    {
        ContactStatus.Received => "received",
        ContactStatus.Analyzing => "analyzing",
        ContactStatus.AwaitingDispatch => "awaitingDispatch",
        ContactStatus.PendingReview => "pendingReview",
        ContactStatus.Forwarded => "forwarded",
        ContactStatus.Failed => "failed",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null)
    };

    public static string ToWire(this Priority priority) => priority switch
    {
        Priority.Low => "low",
        Priority.Normal => "normal",
        Priority.High => "high",
        Priority.Urgent => "urgent",
        _ => throw new ArgumentOutOfRangeException(nameof(priority), priority, null)
    };

    public static Priority? ParsePriority(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return value.Trim().ToLowerInvariant() switch
        {
            "low" => Priority.Low,
            "normal" => Priority.Normal,
            "high" => Priority.High,
            "urgent" => Priority.Urgent,
            _ => null
        };
    }

    public static ContactStatus? ParseStatus(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return value.Trim().ToLowerInvariant() switch
        {
            "received" => ContactStatus.Received,
            "analyzing" => ContactStatus.Analyzing,
            "awaitingdispatch" => ContactStatus.AwaitingDispatch,
            "pendingreview" => ContactStatus.PendingReview,
            "forwarded" => ContactStatus.Forwarded,
            "failed" => ContactStatus.Failed,
            _ => null
        };
    }
}
