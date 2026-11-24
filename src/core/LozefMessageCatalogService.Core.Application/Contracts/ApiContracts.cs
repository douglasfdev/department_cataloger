using LozefMessageCatalogService.Core.Domain.Contacts;

namespace LozefMessageCatalogService.Core.Application.Contracts;

/// <summary>
/// Request to receive a new contact/message from a customer.
/// </summary>
/// <param name="Channel">Communication channel (e.g., "email", "whatsapp", "chat"). Max 50 chars.</param>
/// <param name="SourceMessageId">Unique identifier from the source system. Max 200 chars.</param>
/// <param name="Content">Message content. 1-10,000 characters, not only whitespace.</param>
public sealed record ReceiveContactRequest(
    string Channel,
    string SourceMessageId,
    string Content);

/// <summary>
/// Response after receiving a contact.
/// </summary>
/// <param name="Id">Contact identifier (protocol).</param>
/// <param name="Status">Current contact status.</param>
/// <param name="ReceivedAt">Server timestamp when contact was received (UTC).</param>
public sealed record ReceiveContactResponse(
    Guid Id,
    string Status,
    DateTime ReceivedAt);

/// <summary>
/// Classification details for a contact.
/// </summary>
/// <param name="Category">Category code.</param>
/// <param name="Priority">Priority level: low, normal, high, urgent.</param>
/// <param name="Subject">Classification subject/title.</param>
/// <param name="DateTime">Reference date/time for classification.</param>
/// <param name="ClassifiedAt">When classification was performed (UTC).</param>
/// <param name="Source">Classification source: automatic, manual, review.</param>
public sealed record ClassificationResponse(
    string Category,
    string Priority,
    string Subject,
    DateTime DateTime,
    DateTime? ClassifiedAt,
    string? Source);

/// <summary>
/// Detailed contact information response.
/// </summary>
/// <param name="Id">Contact identifier.</param>
/// <param name="Content">Original message content.</param>
/// <param name="ReceivedAt">When contact was received (UTC).</param>
/// <param name="Status">Current contact status.</param>
/// <param name="Version">Optimistic concurrency version.</param>
/// <param name="Classification">Classification details if available.</param>
/// <param name="Department">Assigned department ID if forwarded.</param>
/// <param name="FailureCode">Failure code if status is failed.</param>
public sealed record ContactDetailsResponse(
    Guid Id,
    string Content,
    DateTime ReceivedAt,
    string Status,
    ulong Version,
    ClassificationResponse? Classification,
    Guid? Department,
    string? FailureCode);

/// <summary>
/// Single item in catalog list.
/// </summary>
/// <param name="Id">Contact identifier.</param>
/// <param name="DepartmentId">Assigned department if any.</param>
/// <param name="Category">Category code if classified.</param>
/// <param name="Priority">Priority if classified.</param>
/// <param name="Subject">Subject if classified.</param>
/// <param name="Status">Current status.</param>
/// <param name="ReceivedAt">Received timestamp (UTC).</param>
public sealed record CatalogListItemResponse(
    Guid Id,
    Guid? DepartmentId,
    string? Category,
    string? Priority,
    string? Subject,
    string Status,
    DateTime ReceivedAt);

/// <summary>
/// Paginated catalog response with cursor-based pagination.
/// </summary>
/// <param name="Items">Page items.</param>
/// <param name="NextCursor">Opaque cursor for next page, null if no more pages.</param>
public sealed record CatalogPageResponse(
    IReadOnlyList<CatalogListItemResponse> Items,
    string? NextCursor);

/// <summary>
/// Single history event item.
/// </summary>
/// <param name="EventId">Unique event identifier.</param>
/// <param name="Type">Event type (e.g., ContactReceived, ContactClassified, DispatchRequested).</param>
/// <param name="Sequence">Monotonic sequence per contact.</param>
/// <param name="OccurredAt">When event occurred (UTC).</param>
/// <param name="Details">Sanitized event details (no full content/secrets).</param>
public sealed record HistoryItemResponse(
    Guid EventId,
    string Type,
    ulong Sequence,
    DateTime OccurredAt,
    object? Details);

/// <summary>
/// Paginated history response.
/// </summary>
/// <param name="Items">Page items ordered by sequence ascending.</param>
/// <param name="NextCursor">Opaque cursor for next page (sequence-based).</param>
/// <param name="HistoryPending">True if history is incomplete (gaps detected).</param>
public sealed record HistoryPageResponse(
    IReadOnlyList<HistoryItemResponse> Items,
    string? NextCursor,
    bool HistoryPending);

/// <summary>
/// Work item for department inbox.
/// </summary>
/// <param name="DispatchId">Dispatch identifier.</param>
/// <param name="ContactId">Contact identifier.</param>
/// <param name="AvailableAt">When item became available (UTC).</param>
/// <param name="Classification">Classification snapshot at dispatch time.</param>
/// <param name="Read">Whether item has been read by department member.</param>
public sealed record WorkItemResponse(
    Guid DispatchId,
    Guid ContactId,
    DateTime AvailableAt,
    ClassificationResponse? Classification,
    bool Read);

/// <summary>
/// Paginated work items response.
/// </summary>
/// <param name="Items">Page items.</param>
/// <param name="NextCursor">Opaque cursor for next page.</param>
public sealed record WorkItemsPageResponse(
    IReadOnlyList<WorkItemResponse> Items,
    string? NextCursor);

/// <summary>
/// Request for human review of a pending classification.
/// </summary>
/// <param name="OperationId">Idempotency key for this review operation.</param>
/// <param name="Category">Category code to assign.</param>
/// <param name="Priority">Priority level: low, normal, high, urgent.</param>
/// <param name="Subject">Subject/title (1-200 chars, trimmed).</param>
/// <param name="Justification">Reason for this classification (1-1000 chars, trimmed).</param>
public sealed record ReviewContactRequest(
    Guid OperationId,
    string Category,
    string Priority,
    string Subject,
    string Justification);

/// <summary>
/// Response after human review.
/// </summary>
/// <param name="Id">Contact identifier.</param>
/// <param name="Status">New contact status.</param>
/// <param name="Version">New optimistic concurrency version.</param>
public sealed record ReviewContactResponse(
    Guid Id,
    string Status,
    ulong Version);

/// <summary>
/// Request to reprocess a failed contact.
/// </summary>
/// <param name="OperationId">Idempotency key for this reprocess operation.</param>
/// <param name="Justification">Reason for reprocessing (1-1000 chars, trimmed).</param>
public sealed record ReprocessContactRequest(
    Guid OperationId,
    string Justification);

/// <summary>
/// Response after reprocess request.
/// </summary>
/// <param name="Id">Contact identifier.</param>
/// <param name="OperationId">Operation identifier that was used.</param>
/// <param name="Status">Contact status after reprocess.</param>
public sealed record ReprocessContactResponse(
    Guid Id,
    Guid OperationId,
    string Status);

/// <summary>
/// Mapping extensions for API contract enums.
/// </summary>
public static class ApiMapping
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