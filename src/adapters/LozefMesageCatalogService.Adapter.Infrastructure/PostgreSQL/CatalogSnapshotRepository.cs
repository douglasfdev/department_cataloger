using System.Text.Json;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Domain.Classification;
using LozefMessageCatalogService.Core.Domain.Departments;
using Microsoft.EntityFrameworkCore;

namespace LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL;

/// <summary>
/// Implements ICatalogSnapshotPort for retrieving published catalog snapshots and candidates.
/// </summary>
public sealed class CatalogSnapshotRepository(CatalogDbContext dbContext) : ICatalogSnapshotPort
{
    public async Task<CatalogSnapshot?> GetPublishedSnapshotAsync(CancellationToken ct = default)
    {
        var revision = await dbContext.CatalogRevisions
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.State == CatalogRevisionState.Published, ct);

        if (revision is null)
            return null;

        return await BuildSnapshotAsync(revision.Id, ct);
    }

    public async Task<CatalogSnapshot?> GetSnapshotAsync(Guid revisionId, CancellationToken ct = default)
    {
        var revision = await dbContext.CatalogRevisions
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == revisionId, ct);

        if (revision is null)
            return null;

        return await BuildSnapshotAsync(revisionId, ct);
    }

    public async Task<CandidateResult> GetCandidatesAsync(
        string normalizedText,
        string? productScope,
        int maxCandidates,
        int maxTotalChars,
        int maxTotalTokens,
        CancellationToken ct = default)
    {
        var snapshot = await GetPublishedSnapshotAsync(ct);
        if (snapshot is null)
        {
            return new CandidateResult([], 0, false, null, "", Guid.Empty);
        }

        var candidates = new List<CatalogCandidate>();
        var totalChars = 0;
        var totalMatches = 0;

        foreach (var category in snapshot.Categories.Where(c => c.Enabled))
        {
            foreach (var problem in category.Problems.Where(p => p.Enabled && p.AppliesToProduct(productScope)))
            {
                var (score, reason) = ComputeMatchScore(normalizedText, problem);
                if (score > 0)
                {
                    totalMatches++;
                    var department = snapshot.Departments.First(d => d.Id == category.DepartmentId);
                    var candidate = new CatalogCandidate(
                        Problem: problem,
                        Category: category,
                        Department: department,
                        LexicalScore: score,
                        MatchReason: reason);

                    candidates.Add(candidate);
                    totalChars += problem.Name.Length + (problem.Description?.Length ?? 0);
                    totalChars += problem.Synonyms.Sum(s => s.Length);
                    totalChars += problem.PositiveExamples.Sum(s => s.Length);
                    totalChars += problem.NegativeExamples.Sum(s => s.Length);
                }
            }
        }

        // Stable ordering: score DESC, then problemId ASC
        candidates.Sort((a, b) =>
        {
            var scoreCompare = b.LexicalScore.CompareTo(a.LexicalScore);
            if (scoreCompare != 0) return scoreCompare;
            return a.Problem.ProblemId.CompareTo(b.Problem.ProblemId);
        });

        // Apply limits
        var truncated = false;
        string? truncationReason = null;

        if (candidates.Count > maxCandidates)
        {
            candidates = candidates.Take(maxCandidates).ToList();
            truncated = true;
            truncationReason = $"maxCandidates ({maxCandidates}) exceeded";
        }

        if (totalChars > maxTotalChars)
        {
            truncated = true;
            truncationReason = string.IsNullOrEmpty(truncationReason)
                ? $"maxTotalChars ({maxTotalChars}) exceeded"
                : $"{truncationReason}; maxTotalChars ({maxTotalChars}) exceeded";
        }

        // Token limit is approximate
        var estimatedTokens = totalChars / 4;
        if (estimatedTokens > maxTotalTokens)
        {
            truncated = true;
            truncationReason = string.IsNullOrEmpty(truncationReason)
                ? $"maxTotalTokens ({maxTotalTokens}) exceeded (estimated)"
                : $"{truncationReason}; maxTotalTokens ({maxTotalTokens}) exceeded";
        }

        return new CandidateResult(
            candidates,
            totalMatches,
            truncated,
            truncationReason,
            snapshot.CatalogVersion,
            snapshot.RevisionId);
    }

    private async Task<CatalogSnapshot> BuildSnapshotAsync(Guid revisionId, CancellationToken ct)
    {
        var revision = await dbContext.CatalogRevisions
            .AsNoTracking()
            .FirstAsync(r => r.Id == revisionId, ct);

        var problems = await dbContext.CatalogProblems
            .AsNoTracking()
            .Where(p => p.Enabled)
            .ToListAsync(ct);

        var categories = await dbContext.Categories
            .AsNoTracking()
            .Where(c => c.Enabled)
            .ToListAsync(ct);

        var departments = await dbContext.Departments
            .AsNoTracking()
            .Where(d => d.Active)
            .ToListAsync(ct);

        var categorySnapshots = new List<CategorySnapshot>();
        foreach (var category in categories)
        {
            var catProblems = problems
                .Where(p => p.CategoryCode == category.Code && p.Enabled)
                .Select(p => new ProblemSnapshot(
                    ProblemId: p.Id,
                    CategoryCode: p.CategoryCode,
                    Name: p.Name,
                    Description: p.Description,
                    Synonyms: p.Synonyms,
                    PositiveExamples: p.PositiveExamples,
                    NegativeExamples: p.NegativeExamples,
                    Inclusions: p.Inclusions,
                    Exclusions: p.Exclusions,
                    ProductScopes: p.ProductScopes,
                    DisplayOrder: p.DisplayOrder,
                    Enabled: p.Enabled))
                .OrderBy(p => p.DisplayOrder)
                .ThenBy(p => p.ProblemId)
                .ToList();

            var dept = departments.FirstOrDefault(d => d.Id == category.DepartmentId);
            if (dept is null) continue;

            categorySnapshots.Add(new CategorySnapshot(
                Code: category.Code,
                Name: category.Name,
                Description: category.Description,
                DepartmentId: category.DepartmentId,
                DepartmentCode: dept.Code,
                DepartmentName: dept.Name,
                Enabled: category.Enabled,
                Problems: catProblems));
        }

        var departmentSnapshots = departments.Select(d => new DepartmentSnapshot(
            Id: d.Id,
            Code: d.Code,
            Name: d.Name,
            Active: d.Active)).ToList();

        return new CatalogSnapshot(
            RevisionId: revision.Id,
            CatalogVersion: revision.SemanticVersion,
            PublishedAt: revision.PublishedAt ?? revision.CreatedAt,
            Categories: categorySnapshots,
            Departments: departmentSnapshots);
    }

    private static (double score, MatchReason reason) ComputeMatchScore(string normalizedText, ProblemSnapshot problem)
    {
        // Exact match on positive examples (highest score)
        foreach (var example in problem.PositiveExamples)
        {
            if (string.Equals(normalizedText, example, StringComparison.OrdinalIgnoreCase))
                return (1.0, MatchReason.PositiveExample);
        }

        // Match on synonyms
        foreach (var synonym in problem.Synonyms)
        {
            if (normalizedText.Contains(synonym, StringComparison.OrdinalIgnoreCase))
                return (0.9, MatchReason.Synonym);
        }

        // Match on inclusions
        foreach (var inclusion in problem.Inclusions)
        {
            if (normalizedText.Contains(inclusion, StringComparison.OrdinalIgnoreCase))
                return (0.8, MatchReason.Inclusion);
        }

        // Match on product scope
        if (problem.ProductScopes.Count > 0)
        {
            // This would need product scope context - simplified here
            return (0.5, MatchReason.ProductScope);
        }

        // Basic lexical similarity on name
        if (normalizedText.Contains(problem.Name, StringComparison.OrdinalIgnoreCase))
            return (0.3, MatchReason.Lexical);

        // Check negative examples (exclusion)
        foreach (var negExample in problem.NegativeExamples)
        {
            if (normalizedText.Contains(negExample, StringComparison.OrdinalIgnoreCase))
                return (0.0, MatchReason.Lexical);
        }

        foreach (var exclusion in problem.Exclusions)
        {
            if (normalizedText.Contains(exclusion, StringComparison.OrdinalIgnoreCase))
                return (0.0, MatchReason.Lexical);
        }

        return (0.0, MatchReason.Lexical);
    }
}