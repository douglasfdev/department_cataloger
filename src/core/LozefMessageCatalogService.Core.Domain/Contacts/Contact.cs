using LozefMessageCatalogService.Core.Domain.Common;

namespace LozefMessageCatalogService.Core.Domain.Contacts;

public sealed class Contact : Entity
{
    public Guid Id { get; private set; }

    /// <summary>Derived from trusted identity; never from the request body.</summary>
    public string CustomerId { get; private set; } = string.Empty;

    public string Channel { get; private set; } = string.Empty;

    public string SourceMessageId { get; private set; } = string.Empty;

    public string Content { get; private set; } = string.Empty;

    /// <summary>SHA-256 (lowercase hex) of UTF-8 content, without normalization.</summary>
    public string ContentHash { get; private set; } = string.Empty;

    public DateTime ReceivedAt { get; private set; }

    public ContactStatus Status { get; private set; }

    public DateTime ExpiresAt { get; private set; }

    public string? CategoryCode { get; private set; }

    public Priority? Priority { get; private set; }

    public string? Subject { get; private set; }

    public DateTime? ClassifiedAt { get; private set; }

    public string? ClassificationSource { get; private set; }

    /// <summary>Structured classifier result, retained independently of subsequent human decisions.
    /// Null for legacy contacts or when no classification result was committed. Never raw provider output.</summary>
    public string? AiAnalysisJson { get; private set; }

    public void RecordAiAnalysis(string structuredResultJson) => AiAnalysisJson = structuredResultJson;

    public Guid? DepartmentId { get; private set; }

    /// <summary>Catalog version (semantic) used for this classification (audit).</summary>
    public string? CatalogVersion { get; private set; }

    /// <summary>Stable problem ID selected during classification (audit).</summary>
    public Guid? ProblemId { get; private set; }

    private Contact() { }

    private Contact(
        Guid id,
        string customerId,
        string channel,
        string sourceMessageId,
        string content,
        string contentHash,
        DateTime receivedAt)
    {
        Id = id;
        CustomerId = customerId;
        Channel = channel;
        SourceMessageId = sourceMessageId;
        Content = content;
        ContentHash = contentHash;
        ReceivedAt = receivedAt;
        ExpiresAt = receivedAt.AddDays(90);
        Status = ContactStatus.Received;
        Version = 1;
    }

    /// <summary>Creates a new contact, validating all input constraints.</summary>
    public static Contact Create(
        Guid id,
        string customerId,
        string channel,
        string sourceMessageId,
        string content,
        DateTime receivedAtUtc)
    {
        if (string.IsNullOrWhiteSpace(customerId))
            throw new DomainException("customer_id_required", "CustomerId is required.");
        if (!Text.IsValid(channel, 1, 50))
            throw new DomainException("channel_invalid", "Channel must be 1-50 characters.");
        if (!Text.IsValid(sourceMessageId, 1, 200))
            throw new DomainException("source_message_id_invalid", "SourceMessageId must be 1-200 characters.");
        if (!Text.IsValid(content, 1, 10000))
            throw new DomainException("content_invalid", "Content must be 1-10.000 characters and not only whitespace.");

        var received = DateTime.SpecifyKind(receivedAtUtc, DateTimeKind.Utc);
        return new Contact(id, customerId, channel, sourceMessageId, content, ComputeHash(content), received);
    }

    public static string ComputeHash(string content)
    {
        byte[] bytes = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(content));
        return Convert.ToHexStringLower(bytes);
    }

    public void MarkAnalyzing()
    {
        if (Status != ContactStatus.Received)
            throw new DomainException("invalid_transition", $"Cannot analyze from {Status}.");
        Status = ContactStatus.Analyzing;
        Version++;
    }

    /// <summary>Applies a valid classification. DateTime and destination are resolved by the server.</summary>
    public void ApplyClassification(
        string categoryCode,
        Priority priority,
        string subject,
        string classificationSource,
        Guid departmentId,
        DateTime classifiedAtUtc,
        string? catalogVersion = null,
        Guid? problemId = null)
    {
        var humanReview = Status == ContactStatus.PendingReview && classificationSource == "manual";
        if (!humanReview && Status != ContactStatus.Analyzing && Status != ContactStatus.Received)
            throw new DomainException("invalid_transition", $"Cannot classify from {Status}.");
        if (string.IsNullOrWhiteSpace(categoryCode))
            throw new DomainException("category_required", "Category is required.");
        if (!Enum.IsDefined(priority))
            throw new DomainException("priority_invalid", $"Invalid priority: {priority}.");

        string? trimmed = Text.TrimOrNull(subject);
        if (trimmed is null || trimmed.Length > 200)
            throw new DomainException("subject_invalid", "Subject must be 1-200 characters after trim.");

        CategoryCode = categoryCode;
        Priority = priority;
        Subject = trimmed;
        ClassificationSource = classificationSource;
        DepartmentId = departmentId;
        ClassifiedAt = DateTime.SpecifyKind(classifiedAtUtc, DateTimeKind.Utc);
        CatalogVersion = catalogVersion;
        ProblemId = problemId;
        Status = ContactStatus.AwaitingDispatch;
        Version++;
    }

    public void MoveToPendingReview()
    {
        if (Status is ContactStatus.Forwarded)
            throw new DomainException("invalid_transition", "Cannot change a forwarded contact.");
        Status = ContactStatus.PendingReview;
        Version++;
    }

    public void MarkForwarded()
    {
        if (Status != ContactStatus.AwaitingDispatch)
            throw new DomainException("invalid_transition", $"Cannot forward from {Status}.");
        Status = ContactStatus.Forwarded;
        Version++;
    }

    public void MarkFailed()
    {
        if (Status is ContactStatus.Forwarded or ContactStatus.Failed)
            throw new DomainException("invalid_transition", $"Cannot fail from {Status}.");
        Status = ContactStatus.Failed;
        Version++;
    }

    /// <summary>Used by authorized recovery: failed -> received or awaitingDispatch.</summary>
    public void RecoverForReprocess()
    {
        if (Status != ContactStatus.Failed)
            throw new DomainException("invalid_transition", "Reprocess requires failed status.");
        Status = (CategoryCode is not null && DepartmentId is not null)
            ? ContactStatus.AwaitingDispatch
            : ContactStatus.Received;
        Version++;
    }

    public bool IsExpired(DateTime nowUtc) => nowUtc > ExpiresAt;
}

public enum ContactStatus
{
    Received,
    Analyzing,
    AwaitingDispatch,
    PendingReview,
    Forwarded,
    Failed
}

public enum Priority
{
    Low,
    Normal,
    High,
    Urgent
}