using System.Text.Json;
using LozefMessageCatalogService.Core.Domain.Classification;
using LozefMessageCatalogService.Core.Domain.Departments;

namespace LozefMessageCatalogService.Core.Application.Ports;

/// <summary>
/// Published catalog snapshot for classification (read-only, versioned).
/// Contains categories, problems, and department mappings at a specific version.
/// </summary>
public sealed record CatalogSnapshot(
    Guid RevisionId,
    string CatalogVersion,
    DateTime PublishedAt,
    IReadOnlyList<CategorySnapshot> Categories,
    IReadOnlyList<DepartmentSnapshot> Departments);

/// <summary>
/// Category in a published snapshot.</summary>
public sealed record CategorySnapshot(
    string Code,
    string Name,
    string? Description,
    Guid DepartmentId,
    string DepartmentCode,
    string DepartmentName,
    bool Enabled,
    IReadOnlyList<ProblemSnapshot> Problems);

/// <summary>
/// Problem in a published snapshot.</summary>
public sealed record ProblemSnapshot(
    Guid ProblemId,
    string CategoryCode,
    string Name,
    string? Description,
    IReadOnlyList<string> Synonyms,
    IReadOnlyList<string> PositiveExamples,
    IReadOnlyList<string> NegativeExamples,
    IReadOnlyList<string> Inclusions,
    IReadOnlyList<string> Exclusions,
    IReadOnlyList<string> ProductScopes,
    int DisplayOrder,
    bool Enabled = true)
{
    /// <summary>
    /// Checks if this problem applies to a given product scope.
    /// </summary>
    public bool AppliesToProduct(string? productScope)
    {
        if (string.IsNullOrWhiteSpace(productScope) || ProductScopes.Count == 0)
            return true;

        return ProductScopes.Contains(productScope, StringComparer.OrdinalIgnoreCase);
    }
};

/// <summary>
/// Department in a published snapshot.</summary>
public sealed record DepartmentSnapshot(
    Guid Id,
    string Code,
    string Name,
    bool Active);

/// <summary>
/// Candidate problem retrieved for classification.</summary>
public sealed record CatalogCandidate(
    ProblemSnapshot Problem,
    CategorySnapshot Category,
    DepartmentSnapshot Department,
    double LexicalScore,
    MatchReason MatchReason);

/// <summary>
/// Reason a problem was selected as a candidate.</summary>
public enum MatchReason
{
    /// <summary>Matched by normalized text similarity.</summary>
    Lexical = 0,

    /// <summary>Matched by synonym.</summary>
    Synonym = 1,

    /// <summary>Matched by positive example.</summary>
    PositiveExample = 2,

    /// <summary>Matched by inclusion rule.</summary>
    Inclusion = 3,

    /// <summary>Matched by product scope.</summary>
    ProductScope = 4
}

/// <summary>
/// Result of candidate retrieval with metadata.</summary>
public sealed record CandidateResult(
    IReadOnlyList<CatalogCandidate> Candidates,
    int TotalMatches,
    bool Truncated,
    string? TruncationReason,
    string CatalogVersion,
    Guid RevisionId);

/// <summary>
/// Text normalization policy (versioned, deterministic).</summary>
public sealed record NormalizationPolicy(
    string Version,
    bool Lowercase,
    bool RemoveDiacritics,
    bool CollapseWhitespace,
    bool RemovePunctuation,
    IReadOnlyList<string> ProtectedTerms);

/// <summary>
/// Normalized text result (original preserved, normalized copy for search).</summary>
public sealed record NormalizedText(
    string Original,
    string Normalized,
    string PolicyVersion);

/// <summary>
/// Port for retrieving published catalog snapshots and candidates.</summary>
public interface ICatalogSnapshotPort
{
    /// <summary>
    /// Gets the currently published catalog snapshot.
    /// </summary>
    Task<CatalogSnapshot?> GetPublishedSnapshotAsync(CancellationToken ct = default);

    /// <summary>
    /// Gets a specific catalog snapshot by revision ID.
    /// </summary>
    Task<CatalogSnapshot?> GetSnapshotAsync(Guid revisionId, CancellationToken ct = default);

    /// <summary>
    /// Retrieves candidate problems for a given normalized text.
    /// Returns top-K candidates with stable ordering, limits, and truncation metadata.
    /// </summary>
    Task<CandidateResult> GetCandidatesAsync(
        string normalizedText,
        string? productScope,
        int maxCandidates,
        int maxTotalChars,
        int maxTotalTokens,
        CancellationToken ct = default);
}

/// <summary>
/// Port for catalog administration (CRUD, import, publish).</summary>
public interface ICatalogAdministrationPort
{
    /// <summary>
    /// Creates a new draft revision.
    /// </summary>
    Task<CatalogRevision> CreateDraftRevisionAsync(string version, string actor, string? justification, CancellationToken ct = default);

    /// <summary>
    /// Gets a draft revision by ID.
    /// </summary>
    Task<CatalogRevision?> GetDraftRevisionAsync(Guid revisionId, CancellationToken ct = default);

    /// <summary>
    /// Updates a draft revision's categories and problems.
    /// </summary>
    Task UpdateDraftRevisionAsync(Guid revisionId, CatalogRevisionContent content, string actor, CancellationToken ct = default);

    /// <summary>
    /// Publishes a draft revision (atomic swap with current published).
    /// </summary>
    Task<CatalogRevision> PublishRevisionAsync(Guid revisionId, string actor, string justification, CancellationToken ct = default);

    /// <summary>
    /// Archives a revision (soft delete).
    /// </summary>
    Task ArchiveRevisionAsync(Guid revisionId, string actor, CancellationToken ct = default);

    /// <summary>
    /// Validates a draft revision's integrity (links, duplicates, constraints).
    /// </summary>
    Task<CatalogValidationResult> ValidateRevisionAsync(Guid revisionId, CancellationToken ct = default);

    /// <summary>
    /// Imports catalog from JSON (dry-run or commit).
    /// </summary>
    Task<CatalogImportResult> ImportAsync(JsonElement payload, string actor, bool dryRun, CancellationToken ct = default);
}

/// <summary>
/// Content of a catalog revision (categories + problems).</summary>
public sealed record CatalogRevisionContent(
    IReadOnlyList<CategoryContent> Categories,
    IReadOnlyList<ProblemContent> Problems);

/// <summary>
/// Category content for revision.</summary>
public sealed record CategoryContent(
    string Code,
    string Name,
    string? Description,
    Guid DepartmentId,
    bool Enabled,
    IReadOnlyList<Guid> ProblemIds);

/// <summary>
/// Problem content for revision.</summary>
public sealed record ProblemContent(
    Guid Id,
    string CategoryCode,
    string Name,
    string? Description,
    IReadOnlyList<string> Synonyms,
    IReadOnlyList<string> PositiveExamples,
    IReadOnlyList<string> NegativeExamples,
    IReadOnlyList<string> Inclusions,
    IReadOnlyList<string> Exclusions,
    IReadOnlyList<string> ProductScopes,
    bool Enabled,
    int DisplayOrder);

/// <summary>
/// Result of catalog validation.</summary>
public sealed record CatalogValidationResult(
    bool IsValid,
    IReadOnlyList<CatalogValidationError> Errors);

/// <summary>
/// Catalog validation error.</summary>
public sealed record CatalogValidationError(
    string Code,
    string Message,
    string? EntityType,
    string? EntityId);

/// <summary>
/// Result of catalog import.</summary>
public sealed record CatalogImportResult(
    bool Success,
    Guid? RevisionId,
    IReadOnlyList<CatalogValidationError> Errors,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Port for text normalization.</summary>
public interface ITextNormalizer
{
    /// <summary>
    /// Normalizes text according to the current policy.
    /// Original text is NEVER modified; only a normalized copy is returned.
    /// </summary>
    NormalizedText Normalize(string text);

    /// <summary>
    /// Gets the current normalization policy.</summary>
    NormalizationPolicy GetPolicy();
}