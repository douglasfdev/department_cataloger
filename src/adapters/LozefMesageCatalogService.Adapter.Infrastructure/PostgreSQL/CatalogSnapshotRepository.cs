using System.Text.Json;
using LozefMessageCatalogService.Core.Application.Ports;
using Microsoft.EntityFrameworkCore;

namespace LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL;

/// <summary>Reads immutable content frozen at publication; never joins current catalog tables.</summary>
public sealed class CatalogSnapshotRepository(CatalogDbContext dbContext) : ICatalogSnapshotPort
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<CatalogSnapshot?> GetPublishedSnapshotAsync(CancellationToken ct = default)
    {
        var revisionId = await dbContext.CatalogPublications.AsNoTracking()
            .Where(p => p.Id == 1).Select(p => p.RevisionId).FirstOrDefaultAsync(ct);
        return revisionId is null ? null : await GetSnapshotAsync(revisionId.Value, ct);
    }

    public async Task<CatalogSnapshot?> GetSnapshotAsync(Guid revisionId, CancellationToken ct = default)
    {
        var payload = await dbContext.CatalogRevisionSnapshots.AsNoTracking()
            .Where(s => s.RevisionId == revisionId).Select(s => s.PayloadJson).FirstOrDefaultAsync(ct);
        return payload is null ? null : JsonSerializer.Deserialize<CatalogSnapshot>(payload, Json);
    }

    public async Task<CandidateResult> GetCandidatesAsync(string normalizedText, string? productScope,
        int maxCandidates, int maxTotalChars, int maxTotalTokens, CancellationToken ct = default)
    {
        var snapshot = await GetPublishedSnapshotAsync(ct);
        if (snapshot is null) return new([], 0, false, null, "", Guid.Empty);

        var candidates = new List<CatalogCandidate>();
        foreach (var category in snapshot.Categories.Where(c => c.Enabled))
        foreach (var problem in category.Problems.Where(p => p.Enabled && p.AppliesToProduct(productScope)))
        {
            var (score, reason) = Score(normalizedText, problem);
            if (score <= 0) continue;
            var department = snapshot.Departments.First(d => d.Id == category.DepartmentId);
            candidates.Add(new(problem, category, department, score, reason));
        }
        var total = candidates.Count;
        candidates.Sort((a, b) => b.LexicalScore != a.LexicalScore
            ? b.LexicalScore.CompareTo(a.LexicalScore) : a.Problem.ProblemId.CompareTo(b.Problem.ProblemId));

        var truncated = false;
        string? reasonText = null;
        if (candidates.Count > maxCandidates)
        {
            candidates = candidates.Take(maxCandidates).ToList();
            truncated = true; reasonText = $"maxCandidates ({maxCandidates}) exceeded";
        }
        var chars = candidates.Sum(c => c.Problem.Name.Length + (c.Problem.Description?.Length ?? 0)
            + c.Problem.Synonyms.Sum(s => s.Length) + c.Problem.PositiveExamples.Sum(s => s.Length)
            + c.Problem.NegativeExamples.Sum(s => s.Length));
        if (chars > maxTotalChars) { truncated = true; reasonText = "maxTotalChars exceeded"; }
        if (chars / 4 > maxTotalTokens) { truncated = true; reasonText = "maxTotalTokens exceeded (estimated)"; }
        return new(candidates, total, truncated, reasonText, snapshot.CatalogVersion, snapshot.RevisionId);
    }

    private static (double, MatchReason) Score(string text, ProblemSnapshot problem)
    {
        if (problem.PositiveExamples.Any(e => text.Equals(e, StringComparison.OrdinalIgnoreCase))) return (1.0, MatchReason.PositiveExample);
        if (problem.Synonyms.Any(s => text.Contains(s, StringComparison.OrdinalIgnoreCase))) return (0.9, MatchReason.Synonym);
        if (problem.Inclusions.Any(s => text.Contains(s, StringComparison.OrdinalIgnoreCase))) return (0.8, MatchReason.Inclusion);
        if (problem.NegativeExamples.Any(s => text.Contains(s, StringComparison.OrdinalIgnoreCase))) return (0, MatchReason.Lexical);
        if (problem.Exclusions.Any(s => text.Contains(s, StringComparison.OrdinalIgnoreCase))) return (0, MatchReason.Lexical);
        if (text.Contains(problem.Name, StringComparison.OrdinalIgnoreCase)) return (0.3, MatchReason.Lexical);
        return (0, MatchReason.Lexical);
    }
}
