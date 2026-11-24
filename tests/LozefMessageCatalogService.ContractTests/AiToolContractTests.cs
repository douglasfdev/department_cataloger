using System.Text.Json.Nodes;
using Json.Schema;
using Xunit;

namespace LozefMessageCatalogService.ContractTests;

/// <summary>
/// Evaluates the checked-in backend contracts, not a reconstructed schema or classifier.
/// Snapshot membership, trimming and routing policy belong to the classifier's later tests.
/// </summary>
public sealed class AiToolContractTests
{
    private const string ProblemId = "88dc1968-a56b-4dd4-b42b-b9105c610bbc";

    private static JsonSchema LoadSchema(string version) => JsonSchema.FromFile(Path.Combine(
        AppContext.BaseDirectory, "Schemas", version == "v1" ? "ai-tool.schema.json" : "ai-tool.v2.schema.json"));

    private static JsonObject Payload(string version) => version == "v1"
        ? new JsonObject
        {
            ["category"] = "financeiro", ["priority"] = "normal",
            ["assunto"] = "Cobrança duplicada", ["needsReview"] = false
        }
        : new JsonObject
        {
            ["catalogVersion"] = "2.1.0", ["problemId"] = ProblemId,
            ["category"] = "financeiro", ["priority"] = "normal",
            ["assunto"] = "Cobrança duplicada", ["needsReview"] = false,
            ["confidence"] = 0.92, ["reasonCode"] = "classified"
        };

    private static void AssertValidity(string version, JsonNode? payload, bool expected)
    {
        var result = LoadSchema(version).Evaluate(payload, new EvaluationOptions
        {
            EvaluateAs = SpecVersion.Draft202012,
            RequireFormatValidation = true,
            OutputFormat = OutputFormat.List
        });
        Assert.True(result.IsValid == expected,
            $"{version}: expected valid={expected}, actual={result.IsValid}. Payload: {payload}. " +
            $"Evaluation: {System.Text.Json.JsonSerializer.Serialize(result)}");
    }

    [Theory]
    [InlineData("v1")]
    [InlineData("v2")]
    public void Each_version_accepts_its_own_payload_only(string version)
    {
        var payload = Payload(version);
        AssertValidity(version, payload, true);
        AssertValidity(version == "v1" ? "v2" : "v1", payload, false);
    }

    public static IEnumerable<object[]> RequiredFields()
    {
        foreach (var version in new[] { "v1", "v2" })
        foreach (var field in Payload(version).Select(property => property.Key))
            yield return new object[] { version, field };
    }

    [Theory]
    [MemberData(nameof(RequiredFields))]
    public void Every_contract_field_is_required(string version, string field)
    {
        var payload = Payload(version);
        payload.Remove(field);
        AssertValidity(version, payload, false);
    }

    [Fact]
    public void V2_problemId_is_nullable_but_never_omittable()
    {
        var payload = Payload("v2");
        payload["needsReview"] = true;
        payload["reasonCode"] = "unknown";
        payload["category"] = null;
        payload["problemId"] = null;
        AssertValidity("v2", payload, true);
        payload.Remove("problemId");
        AssertValidity("v2", payload, false);
    }

    [Theory]
    [InlineData("v1")]
    [InlineData("v2")]
    public void Unknown_and_server_owned_properties_are_rejected(string version)
    {
        foreach (var field in new[] { "extra", "departmentId", "receivedAt", "dateTime", "toolName" })
        {
            var payload = Payload(version);
            payload[field] = "untrusted";
            AssertValidity(version, payload, false);
        }
    }

    [Theory]
    [InlineData("low", true)]
    [InlineData("normal", true)]
    [InlineData("high", true)]
    [InlineData("urgent", true)]
    [InlineData("HIGH", false)]
    [InlineData("critical", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Priority_enum_is_enforced_in_both_versions(string? priority, bool valid)
    {
        foreach (var version in new[] { "v1", "v2" })
        {
            var payload = Payload(version);
            payload["priority"] = priority;
            AssertValidity(version, payload, valid);
        }
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("ambiguity")]
    [InlineData("multiple_intents")]
    [InlineData("low_confidence")]
    [InlineData("insufficient_context")]
    [InlineData("candidate_truncated")]
    [InlineData("candidate_absent")]
    [InlineData("schema_invalid")]
    [InlineData("injection_detected")]
    [InlineData("extras_rejected")]
    [InlineData("allowlist_violation")]
    [InlineData("incoherent_fields")]
    public void Review_reasons_are_valid_only_with_needsReview(string reason)
    {
        var payload = Payload("v2");
        payload["reasonCode"] = reason;
        AssertValidity("v2", payload, false);
        payload["needsReview"] = true;
        AssertValidity("v2", payload, true);
        payload["category"] = null;
        payload["problemId"] = null;
        AssertValidity("v2", payload, true);
    }

    [Theory]
    [InlineData("classified")]
    [InlineData("UNKNOWN")]
    [InlineData("arbitrary_reason")]
    [InlineData("")]
    [InlineData(null)]
    public void Review_rejects_classified_and_unknown_reason_codes(string? reason)
    {
        var payload = Payload("v2");
        payload["needsReview"] = true;
        payload["reasonCode"] = reason;
        AssertValidity("v2", payload, false);
    }

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(false, false, true, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, true, true, true)]
    [InlineData(true, false, false, true)]
    [InlineData(true, false, true, false)]
    [InlineData(true, true, false, false)]
    [InlineData(true, true, true, true)]
    public void V2_enforces_category_problem_pair_and_review_coherence(
        bool review, bool hasCategory, bool hasProblem, bool valid)
    {
        var payload = Payload("v2");
        payload["needsReview"] = review;
        payload["reasonCode"] = review ? "unknown" : "classified";
        payload["category"] = hasCategory ? "financeiro" : null;
        payload["problemId"] = hasProblem ? ProblemId : null;
        AssertValidity("v2", payload, valid);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void V2_rejects_invalid_uuid_in_both_branches(bool review)
    {
        var payload = Payload("v2");
        payload["needsReview"] = review;
        payload["reasonCode"] = review ? "unknown" : "classified";
        payload["problemId"] = "not-a-uuid";
        AssertValidity("v2", payload, false);
    }

    [Theory]
    [InlineData(-0.01, false)]
    [InlineData(0, true)]
    [InlineData(0.5, true)]
    [InlineData(1, true)]
    [InlineData(1.01, false)]
    public void V2_confidence_has_inclusive_unit_interval(double confidence, bool valid)
    {
        var payload = Payload("v2");
        payload["confidence"] = confidence;
        AssertValidity("v2", payload, valid);
    }

    [Theory]
    [InlineData("v1", "assunto", 0, false)]
    [InlineData("v1", "assunto", 1, true)]
    [InlineData("v1", "assunto", 200, true)]
    [InlineData("v1", "assunto", 201, false)]
    [InlineData("v2", "assunto", 0, false)]
    [InlineData("v2", "assunto", 1, true)]
    [InlineData("v2", "assunto", 200, true)]
    [InlineData("v2", "assunto", 201, false)]
    [InlineData("v2", "catalogVersion", 0, false)]
    [InlineData("v2", "catalogVersion", 1, true)]
    [InlineData("v2", "catalogVersion", 50, true)]
    [InlineData("v2", "catalogVersion", 51, false)]
    [InlineData("v2", "category", 0, false)]
    [InlineData("v2", "category", 1, true)]
    [InlineData("v2", "category", 50, true)]
    [InlineData("v2", "category", 51, false)]
    public void String_length_boundaries_are_enforced(string version, string field, int length, bool valid)
    {
        var payload = Payload(version);
        payload[field] = new string('a', length);
        AssertValidity(version, payload, valid);
    }

    [Theory]
    [MemberData(nameof(RequiredFields))]
    public void Fields_reject_wrong_json_types(string version, string field)
    {
        var payload = Payload(version);
        payload[field] = new JsonArray();
        AssertValidity(version, payload, false);
        if (field is "category" or "problemId") return;
        payload[field] = null;
        AssertValidity(version, payload, false);
    }

    [Theory]
    [InlineData("v1")]
    [InlineData("v2")]
    public void Root_must_be_an_object(string version)
    {
        AssertValidity(version, new JsonArray(), false);
        AssertValidity(version, JsonValue.Create("not an object"), false);
        AssertValidity(version, null, false);
    }

    [Fact]
    public void Legacy_review_keeps_nullable_category_without_inventing_v2_fields()
    {
        var payload = Payload("v1");
        payload["category"] = null;
        payload["needsReview"] = true;
        AssertValidity("v1", payload, true);
        AssertValidity("v2", payload, false);
    }

    [Theory]
    [InlineData("problemId")]
    [InlineData("catalogVersion")]
    [InlineData("confidence")]
    [InlineData("reasonCode")]
    public void Legacy_schema_rejects_v2_only_fields(string field)
    {
        var payload = Payload("v1");
        payload[field] = field == "problemId" ? ProblemId : "untrusted";
        AssertValidity("v1", payload, false);
    }

    [Fact]
    public void Legacy_schema_alone_cannot_prove_a_safe_classification()
    {
        // v1 only constrains shape. needsReview=false with no category still validates, which is
        // exactly why configuration.md forbids promoting v1 to a trusted v2 decision.
        var payload = Payload("v1");
        payload["category"] = null;
        payload["needsReview"] = false;
        AssertValidity("v1", payload, true);

        var v2 = Payload("v2");
        v2["category"] = null;
        v2["problemId"] = null;
        v2["needsReview"] = false;
        AssertValidity("v2", v2, false);
    }

    [Theory]
    [InlineData("v1")]
    [InlineData("v2")]
    public void Schema_does_not_trim_assunto_so_policy_must_gate_it(string version)
    {
        // minLength counts whitespace, so "   " validates here. Trim/non-blank rejection is a
        // backend rule (configuration.md) and must be enforced by the classifier/policy later.
        var payload = Payload(version);
        payload["assunto"] = "   ";
        AssertValidity(version, payload, true);
    }
}
