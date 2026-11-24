using LozefMessageCatalogService.Core.Application.Policies;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Domain.Contacts;
using Xunit;

namespace LozefMessageCatalogService.UnitTests.Application;

public sealed class CatalogClassificationTests
{
    private static readonly string[] ReasonCodes = new[]
    {
        "classified", "unknown", "ambiguity", "multiple_intents",
        "low_confidence", "insufficient_context", "candidate_truncated", "candidate_absent",
        "schema_invalid", "injection_detected", "extras_rejected", "allowlist_violation", "incoherent_fields"
    };

    [Fact]
    public void ClassificationResult_Review_WithReasonCode()
    {
        var review = ClassificationResult.Review("unknown");
        Assert.True(review.NeedsReview);
        Assert.Null(review.CategoryCode);
        Assert.Null(review.Priority);
        Assert.Null(review.Subject);
        Assert.Equal("unknown", review.ReasonCode);
    }

    [Fact]
    public void ClassificationResult_Review_WithReasonCodeAndConfidence()
    {
        var review = ClassificationResult.Review("low_confidence", "low_confidence", 0.65);
        Assert.True(review.NeedsReview);
        Assert.Equal("low_confidence", review.ReasonCode);
        Assert.Equal(0.65, review.Confidence);
    }

    [Fact]
    public void ClassificationResult_ValidClassification_ReturnsCorrectFields()
    {
        var classification = new ClassificationResult(
            false, "FIN", Priority.Normal, "Cobrança duplicada", null,
            ReasonCode: "classified", Confidence: 0.92, ProblemId: Guid.NewGuid(), "1.0.0");

        Assert.False(classification.NeedsReview);
        Assert.Equal("FIN", classification.CategoryCode);
        Assert.Equal(Priority.Normal, classification.Priority);
        Assert.Equal("Cobrança duplicada", classification.Subject);
        Assert.Equal("classified", classification.ReasonCode);
        Assert.Equal(0.92, classification.Confidence);
        Assert.NotNull(classification.ProblemId);
        Assert.NotNull(classification.CatalogVersion);
    }

    [Fact]
    public void Policy_AutoRouting_AllowsConfidentAutoClassification()
    {
        var departmentId = Guid.NewGuid();
        var policy = new AutomaticClassificationPolicy();
        var result = new ClassificationResult(
            false, "FIN", Priority.Normal, "Cobrança duplicada", null,
            ReasonCode: "classified", Confidence: 0.92, ProblemId: Guid.NewGuid(), "1.0.0");

        var autoRoute = policy.ShouldRouteAutomatically(result, "FIN", categoryEnabled: true, departmentActive: true);
        Assert.True(autoRoute);
    }

    [Fact]
    public void Policy_AutoRouting_RejectsLowConfidence()
    {
        var policy = new AutomaticClassificationPolicy();
        var result = new ClassificationResult(
            false, "FIN", Priority.Normal, "Dúvida",
            null, ReasonCode: "classified", Confidence: 0.60, ProblemId: Guid.NewGuid(), "1.0.0");

        var autoRoute = policy.ShouldRouteAutomatically(result, "FIN", categoryEnabled: true, departmentActive: true);
        Assert.False(autoRoute);
    }

    [Fact]
    public void Policy_AutoRouting_RejectsNeedsReview()
    {
        var policy = new AutomaticClassificationPolicy();
        var result = ClassificationResult.Review("unknown");

        var autoRoute = policy.ShouldRouteAutomatically(result, null, categoryEnabled: true, departmentActive: true);
        Assert.False(autoRoute);
    }

    [Fact]
    public void Classifier_V2_ReasonCodes_AllValid()
    {
        foreach (var reasonCode in ReasonCodes)
        {
            var result = new ClassificationResult(
                true, null, null, null, null,
                ReasonCode: reasonCode, Confidence: 0.5);

            Assert.NotNull(result.ReasonCode);
            Assert.True(result.ReasonCode == reasonCode);
        }
    }

    [Fact]
    public void Classifier_V2_ReasonCode_CannotBeClassified_WhenNeedsReview()
    {
        var result = new ClassificationResult(
            true, null, null, null, null,
            ReasonCode: "unknown", Confidence: 0.5);

        Assert.NotNull(result.ReasonCode);
        if (result.NeedsReview)
        {
            Assert.NotEqual("classified", result.ReasonCode);
        }
    }

    [Fact]
    public void Classifier_V2_ReasonCodeMustBeClassified_WhenNeedsReviewFalse()
    {
        var result = new ClassificationResult(
            false, "FIN", Priority.Normal, "Test", null,
            ReasonCode: "classified", Confidence: 0.92, ProblemId: Guid.NewGuid(), "1.0.0");

        Assert.False(result.NeedsReview);
        Assert.Equal("classified", result.ReasonCode);
    }
}