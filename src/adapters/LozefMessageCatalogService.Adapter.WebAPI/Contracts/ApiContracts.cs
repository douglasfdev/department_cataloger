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
