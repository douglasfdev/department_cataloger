using LozefMessageCatalogService.Core.Domain.Contacts;

namespace LozefMessageCatalogService.Core.Application.Ports;

public sealed record ReviewDecision(string Category, Priority Priority, string Subject, string Justification, DateTime CreatedAt);
public sealed record ReviewCategory(string Code, Guid DepartmentId);
public sealed record ContactReviewDetails(Guid Id, string Content, ContactStatus Status, ulong Version,
    ClassificationResult? AiAnalysis, string? Category, Priority? Priority, string? Subject,
    string? ClassificationSource, IReadOnlyList<ReviewDecision> Decisions);

/// <summary>Read model for the operator-only review API. No provider payloads or transport metadata.</summary>
public interface IContactReviewQuery
{
    Task<ContactReviewDetails?> GetAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyList<ReviewCategory>> GetCategoriesAsync(CancellationToken ct);
}
