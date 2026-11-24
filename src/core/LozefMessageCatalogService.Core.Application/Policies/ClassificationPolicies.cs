using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Domain.Contacts;

namespace LozefMessageCatalogService.Core.Application.Policies;

/// <summary>Strategy deciding whether an automatic classification can be applied.</summary>
public interface IClassificationPolicy
{
    bool ShouldRouteAutomatically(ClassificationResult result, string? categoryCode, bool categoryEnabled, bool departmentActive);
}

public sealed class AutomaticClassificationPolicy : IClassificationPolicy
{
    public bool ShouldRouteAutomatically(ClassificationResult result, string? categoryCode, bool categoryEnabled, bool departmentActive)
    {
        if (result.NeedsReview) return false;
        if (string.IsNullOrWhiteSpace(result.CategoryCode)) return false;
        if (result.Priority is null) return false;
        if (string.IsNullOrWhiteSpace(result.Subject)) return false;
        if (!categoryEnabled) return false;
        if (!departmentActive) return false;
        return true;
    }
}

/// <summary>Strategy validating a human review before it is applied.</summary>
public sealed class HumanReviewPolicy
{
    public double MinConfidenceThreshold { get; init; } = 0.85;

    public void EnsureReviewable(Contact contact)
    {
        if (contact.Status != ContactStatus.PendingReview)
            throw new InvalidOperationException($"Review requires PendingReview status, contact is {contact.Status}.");
    }

    public void EnsureCategoryActive(string? categoryCode, bool categoryEnabled, bool departmentActive)
    {
        if (string.IsNullOrWhiteSpace(categoryCode))
            throw new InvalidOperationException("Category is required.");
        if (!categoryEnabled)
            throw new InvalidOperationException("Category is not enabled.");
        if (!departmentActive)
            throw new InvalidOperationException("Department is not active.");
    }
}