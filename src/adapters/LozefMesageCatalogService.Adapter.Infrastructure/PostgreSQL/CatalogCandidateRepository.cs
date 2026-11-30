using System.Globalization;
using System.Text;
using System.Text.Json;
using LozefMessageCatalogService.Core.Application.Ports;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL;

/// <summary>
/// Dedicated candidate retrieval with versioned caching, stable ordering, and lexical-only semantics.
/// Lexical score is a candidate signal only — never treated as truth or automatic routing decision.
/// </summary>
public sealed class CatalogCandidateRepository(
    CatalogDbContext dbContext,
    ILogger<CatalogCandidateRepository> logger) : ICatalogSnapshotPort
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // Cache keyed by CatalogVersion (snapshot.RevisionId would also work but version is human-readable)
    private readonly Dictionary<string, CachedSnapshot> _cache = new();
    private readonly object _cacheLock = new();

    private sealed class CachedSnapshot
    {
        public required CatalogSnapshot Snapshot { get; init; }
        public required DateTime CachedAt { get; init; }
    }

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
        var snapshot = payload is null ? null : JsonSerializer.Deserialize<CatalogSnapshot>(payload, Json);
        return snapshot is null ? null : NormalizeSnapshot(snapshot);
    }

    /// <summary>
    /// Normalizes all problem text fields in the snapshot to match the query normalization (remove diacritics, lowercase, etc.).
    /// This ensures Contains() checks work correctly since queries are normalized but stored catalog text has diacritics.
    /// </summary>
    private static CatalogSnapshot NormalizeSnapshot(CatalogSnapshot snapshot)
    {
        var normalizedCategories = snapshot.Categories.Select(c => c with
        {
            Problems = c.Problems.Select(p => p with
            {
                Synonyms = NormalizeList(p.Synonyms),
                PositiveExamples = NormalizeList(p.PositiveExamples),
                NegativeExamples = NormalizeList(p.NegativeExamples),
                Inclusions = NormalizeList(p.Inclusions),
                Exclusions = NormalizeList(p.Exclusions),
                ProductScopes = NormalizeList(p.ProductScopes)
            }).ToList()
        }).ToList();

        return snapshot with { Categories = normalizedCategories };
    }

    private static IReadOnlyList<string> NormalizeList(IReadOnlyList<string> list)
    {
        return list.Select(NormalizeTerm).ToList();
    }

    private static string NormalizeTerm(string term)
    {
        if (string.IsNullOrEmpty(term)) return term;
        var normalized = term.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(normalized.Length);
        foreach (var c in normalized)
        {
            var unicodeCategory = CharUnicodeInfo.GetUnicodeCategory(c);
            if (unicodeCategory != UnicodeCategory.NonSpacingMark)
                sb.Append(c);
        }
        return sb.ToString().Normalize(NormalizationForm.FormC).ToLowerInvariant();
    }

    public async Task<CandidateResult> GetCandidatesAsync(string normalizedText, string? productScope,
        int maxCandidates, int maxTotalChars, int maxTotalTokens, CancellationToken ct = default)
    {
        var snapshot = await GetOrLoadSnapshotAsync(ct);
        if (snapshot is null)
            return new([], 0, false, null, "", Guid.Empty);

        var candidates = new List<CatalogCandidate>();
        foreach (var category in snapshot.Categories.Where(c => c.Enabled))
        foreach (var problem in category.Problems.Where(p => p.Enabled && p.AppliesToProduct(productScope)))
        {
            // A category can reference a department that was deactivated after the snapshot was
            // taken. Such a category is not routable, so it must not become a candidate.
            var department = snapshot.Departments.FirstOrDefault(d => d.Id == category.DepartmentId && d.Active);
            if (department is null) continue;
            var (score, reason) = Score(normalizedText, problem);
            if (score <= 0) continue;
            candidates.Add(new(problem, category, department, score, reason));
        }

        var total = candidates.Count;

        // Stable ordering: score DESC, then ProblemId ASC (deterministic tie-break)
        candidates.Sort((a, b) =>
            b.LexicalScore != a.LexicalScore
                ? b.LexicalScore.CompareTo(a.LexicalScore)
                : a.Problem.ProblemId.CompareTo(b.Problem.ProblemId));

        // Apply limits with truncation metadata
        var truncated = false;
        string? truncationReason = null;

        if (candidates.Count > maxCandidates)
        {
            candidates = candidates.Take(maxCandidates).ToList();
            truncated = true;
            truncationReason = $"maxCandidates ({maxCandidates}) exceeded";
        }

        // Character budget (sum of problem text fields that will be sent to the model)
        var chars = candidates.Sum(c =>
            c.Problem.Name.Length +
            (c.Problem.Description?.Length ?? 0) +
            c.Problem.Synonyms.Sum(s => s.Length) +
            c.Problem.PositiveExamples.Sum(s => s.Length) +
            c.Problem.NegativeExamples.Sum(s => s.Length) +
            c.Problem.Inclusions.Sum(s => s.Length) +
            c.Problem.Exclusions.Sum(s => s.Length) +
            c.Problem.ProductScopes.Sum(s => s.Length));

        if (chars > maxTotalChars)
        {
            truncated = true;
            truncationReason = "maxTotalChars exceeded";
        }

        // Token budget (rough estimate: 1 token ≈ 4 chars for Portuguese)
        if (chars / 4 > maxTotalTokens)
        {
            truncated = true;
            truncationReason = "maxTotalTokens exceeded (estimated)";
        }

        logger.LogDebug("Candidate retrieval: {Total} total, {Returned} returned, Truncated={Truncated}, Reason={Reason}, Version={Version}",
            total, candidates.Count, truncated, truncationReason ?? "none", snapshot.CatalogVersion);

        return new(candidates, total, truncated, truncationReason, snapshot.CatalogVersion, snapshot.RevisionId);
    }

    private async Task<CatalogSnapshot?> GetOrLoadSnapshotAsync(CancellationToken ct)
    {
        var published = await GetPublishedSnapshotAsync(ct);
        if (published is null) return null;

        var cacheKey = published.CatalogVersion;

        lock (_cacheLock)
        {
            if (_cache.TryGetValue(cacheKey, out var cached))
            {
                logger.LogDebug("Cache hit for catalog version {Version}", cacheKey);
                return cached.Snapshot;
            }
        }

        logger.LogDebug("Cache miss for catalog version {Version}, loading from DB", cacheKey);

        var snapshot = await GetSnapshotAsync(published.RevisionId, ct);
        if (snapshot is not null)
        {
            lock (_cacheLock)
            {
                _cache[cacheKey] = new CachedSnapshot { Snapshot = snapshot, CachedAt = DateTime.UtcNow };
            }
        }
        return snapshot;
    }

    /// <summary>
    /// Invalidates cache for a specific catalog version (called after publication).
    /// </summary>
    public void InvalidateCache(string catalogVersion)
    {
        lock (_cacheLock)
        {
            if (_cache.Remove(catalogVersion))
                logger.LogInformation("Invalidated candidate cache for catalog version {Version}", catalogVersion);
        }
    }

    /// <summary>
    /// Invalidates all cached snapshots.
    /// </summary>
    public void InvalidateAllCache()
    {
        lock (_cacheLock)
        {
            var count = _cache.Count;
            _cache.Clear();
            if (count > 0)
                logger.LogInformation("Invalidated all candidate cache ({Count} entries)", count);
        }
    }

    /// <summary>
    /// Lexical scoring only — returns a signal for the model, not a decision.
    /// Scores: 1.0 exact positive example, 0.9 synonym, 0.8 inclusion, 0.3 name match, 0 none.
    /// Negative examples and exclusions return 0 (filter out).
    /// </summary>
    private static (double Score, MatchReason Reason) Score(string normalizedText, ProblemSnapshot problem)
    {
        // Exact positive example match (highest signal)
        if (problem.PositiveExamples.Any(e => normalizedText.Equals(e, StringComparison.OrdinalIgnoreCase)))
            return (1.0, MatchReason.PositiveExample);

        // Synonym containment
        if (problem.Synonyms.Any(s => normalizedText.Contains(s, StringComparison.OrdinalIgnoreCase)))
            return (0.9, MatchReason.Synonym);

        // Inclusion rule match
        if (problem.Inclusions.Any(s => normalizedText.Contains(s, StringComparison.OrdinalIgnoreCase)))
            return (0.8, MatchReason.Inclusion);

        // Negative example → exclude (score 0)
        if (problem.NegativeExamples.Any(s => normalizedText.Contains(s, StringComparison.OrdinalIgnoreCase)))
            return (0, MatchReason.Lexical);

        // Exclusion rule → exclude (score 0)
        if (problem.Exclusions.Any(s => normalizedText.Contains(s, StringComparison.OrdinalIgnoreCase)))
            return (0, MatchReason.Lexical);

        // Problem name containment (weakest positive signal)
        if (normalizedText.Contains(problem.Name, StringComparison.OrdinalIgnoreCase))
            return (0.3, MatchReason.Lexical);

        return (0, MatchReason.Lexical);
    }
}