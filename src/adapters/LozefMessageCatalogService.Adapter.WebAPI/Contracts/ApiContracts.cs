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
