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
    /// <summary>
    /// Conservative minimum confidence for automatic routing. The value is a self-reported model
    /// score, not a calibrated probability; raising it never proves correctness, only prudence.
    /// When no confidence is provided (legacy v1 path) the policy stays conservative and routes to review.
    /// </summary>
    public double MinConfidence { get; }

    public AutomaticClassificationPolicy(double minConfidence = 0.85)
    {
        if (!double.IsFinite(minConfidence) || minConfidence < 0 || minConfidence > 1)
            throw new ArgumentOutOfRangeException(nameof(minConfidence),
                "MinConfidence must be finite and between zero and one; a configuration value does not prove calibration.");
        MinConfidence = minConfidence;
    }

    public bool ShouldRouteAutomatically(ClassificationResult result, string? categoryCode, bool categoryEnabled, bool departmentActive)
    {
        // Debug logging to console for tracing routing decisions
        System.Console.WriteLine($"[ROUTING] Check: NeedsReview={result.NeedsReview}, CategoryCode={result.CategoryCode}, Priority={result.Priority}, Subject={result.Subject}, CategoryEnabled={categoryEnabled}, DepartmentActive={departmentActive}, ProblemId={result.ProblemId}, CatalogVersion={result.CatalogVersion}, ReasonCode={result.ReasonCode}, Confidence={result.Confidence}, MinConfidence={MinConfidence}");
        
        if (result.NeedsReview) { System.Console.WriteLine("[ROUTING] DENIED: NeedsReview=true"); return false; }
        if (string.IsNullOrWhiteSpace(result.CategoryCode)) { System.Console.WriteLine("[ROUTING] DENIED: CategoryCode empty"); return false; }
        if (result.Priority is null) { System.Console.WriteLine("[ROUTING] DENIED: Priority null"); return false; }
        if (string.IsNullOrWhiteSpace(result.Subject)) { System.Console.WriteLine("[ROUTING] DENIED: Subject empty"); return false; }
        if (!categoryEnabled) { System.Console.WriteLine($"[ROUTING] DENIED: categoryEnabled={categoryEnabled}"); return false; }
        if (!departmentActive) { System.Console.WriteLine($"[ROUTING] DENIED: departmentActive={departmentActive}"); return false; }

        // v2 coherence: a confident auto-route must have a problem id, a catalog version,
        // reasonCode=classified and a confidence at or above the conservative threshold.
        // Missing v2 evidence (legacy v1 shape) is treated as insufficient and goes to review.
        if (result.ProblemId is null) { System.Console.WriteLine("[ROUTING] DENIED: ProblemId null"); return false; }
        if (string.IsNullOrWhiteSpace(result.CatalogVersion)) { System.Console.WriteLine("[ROUTING] DENIED: CatalogVersion empty"); return false; }
        if (!string.Equals(result.ReasonCode, "classified", StringComparison.Ordinal)) { System.Console.WriteLine($"[ROUTING] DENIED: ReasonCode={result.ReasonCode}"); return false; }
        if (result.Confidence is null || result.Confidence.Value < MinConfidence) { System.Console.WriteLine($"[ROUTING] DENIED: Confidence={result.Confidence} < MinConfidence={MinConfidence}"); return false; }

        System.Console.WriteLine($"[ROUTING] ALLOWED: Category={result.CategoryCode}, ProblemId={result.ProblemId}, Confidence={result.Confidence}");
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