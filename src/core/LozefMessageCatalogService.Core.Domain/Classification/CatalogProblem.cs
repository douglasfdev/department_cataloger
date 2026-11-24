using System.Collections.Immutable;
using LozefMessageCatalogService.Core.Domain.Common;

namespace LozefMessageCatalogService.Core.Domain.Classification;

/// <summary>
/// A classification problem within a category.
/// N problems per category, each with stable identity, synonyms, examples, inclusions/exclusions, and product scopes.
/// </summary>
public sealed class CatalogProblem : Entity
{
    /// <summary>Stable problem ID (UUID).</summary>
    public Guid Id { get; private set; }

    /// <summary>Category code this problem belongs to (FK to Category).</summary>
    public string CategoryCode { get; private set; } = string.Empty;

    /// <summary>Human-readable problem name.</summary>
    public string Name { get; private set; } = string.Empty;

    /// <summary>Detailed description of the problem.</summary>
    public string? Description { get; private set; }

    /// <summary>Synonyms and equivalent terms for this problem.</summary>
    public IReadOnlyList<string> Synonyms { get; private set; } = [];

    /// <summary>Positive examples (should match this problem).</summary>
    public IReadOnlyList<string> PositiveExamples { get; private set; } = [];

    /// <summary>Negative examples (should NOT match this problem).</summary>
    public IReadOnlyList<string> NegativeExamples { get; private set; } = [];

    /// <summary>Inclusion rules (keywords/patterns that indicate this problem).</summary>
    public IReadOnlyList<string> Inclusions { get; private set; } = [];

    /// <summary>Exclusion rules (keywords/patterns that rule out this problem).</summary>
    public IReadOnlyList<string> Exclusions { get; private set; } = [];

    /// <summary>Product scopes this problem applies to (empty = all products).</summary>
    public IReadOnlyList<string> ProductScopes { get; private set; } = [];

    /// <summary>Whether this problem is enabled for classification.</summary>
    public bool Enabled { get; private set; }

    /// <summary>Display order within category.</summary>
    public int DisplayOrder { get; private set; }

    private CatalogProblem() { }

    private CatalogProblem(
        Guid id,
        string categoryCode,
        string name,
        string? description,
        IReadOnlyList<string> synonyms,
        IReadOnlyList<string> positiveExamples,
        IReadOnlyList<string> negativeExamples,
        IReadOnlyList<string> inclusions,
        IReadOnlyList<string> exclusions,
        IReadOnlyList<string> productScopes,
        bool enabled,
        int displayOrder)
    {
        Id = id;
        CategoryCode = categoryCode;
        Name = name;
        Description = description;
        Synonyms = synonyms.ToImmutableList();
        PositiveExamples = positiveExamples.ToImmutableList();
        NegativeExamples = negativeExamples.ToImmutableList();
        Inclusions = inclusions.ToImmutableList();
        Exclusions = exclusions.ToImmutableList();
        ProductScopes = productScopes.ToImmutableList();
        Enabled = enabled;
        DisplayOrder = displayOrder;
        Version = 1;
    }

    /// <summary>
    /// Creates a new catalog problem.
    /// </summary>
    public static CatalogProblem Create(
        string categoryCode,
        string name,
        string? description,
        IEnumerable<string>? synonyms = null,
        IEnumerable<string>? positiveExamples = null,
        IEnumerable<string>? negativeExamples = null,
        IEnumerable<string>? inclusions = null,
        IEnumerable<string>? exclusions = null,
        IEnumerable<string>? productScopes = null,
        bool enabled = true,
        int displayOrder = 0)
    {
        if (!Text.IsValid(categoryCode, 1, 50))
            throw new DomainException("catalog_problem_category_invalid", "CategoryCode must be 1-50 characters.");

        if (!Text.IsValid(name, 1, 200))
            throw new DomainException("catalog_problem_name_invalid", "Name must be 1-200 characters.");

        if (description is not null && !Text.HasMaxLength(description, 2000))
            throw new DomainException("catalog_problem_description_invalid", "Description must be at most 2000 characters.");

        var synList = (synonyms ?? []).Where(s => Text.IsValid(s, 1, 200)).ToImmutableList();
        var posList = (positiveExamples ?? []).Where(s => Text.IsValid(s, 1, 1000)).ToImmutableList();
        var negList = (negativeExamples ?? []).Where(s => Text.IsValid(s, 1, 1000)).ToImmutableList();
        var incList = (inclusions ?? []).Where(s => Text.IsValid(s, 1, 200)).ToImmutableList();
        var excList = (exclusions ?? []).Where(s => Text.IsValid(s, 1, 200)).ToImmutableList();
        var scopeList = (productScopes ?? []).Where(s => Text.IsValid(s, 1, 100)).ToImmutableList();

        // Check for duplicates within each list
        if (synList.Count != synList.Distinct(StringComparer.OrdinalIgnoreCase).Count())
            throw new DomainException("catalog_problem_synonyms_duplicate", "Synonyms must be unique (case-insensitive).");

        if (posList.Count != posList.Distinct(StringComparer.OrdinalIgnoreCase).Count())
            throw new DomainException("catalog_problem_positive_duplicate", "Positive examples must be unique (case-insensitive).");

        if (negList.Count != negList.Distinct(StringComparer.OrdinalIgnoreCase).Count())
            throw new DomainException("catalog_problem_negative_duplicate", "Negative examples must be unique (case-insensitive).");

        // Positive and negative examples must not overlap
        var overlap = posList.Intersect(negList, StringComparer.OrdinalIgnoreCase).Any();
        if (overlap)
            throw new DomainException("catalog_problem_example_overlap", "Positive and negative examples must not overlap.");

        return new CatalogProblem(
            Guid.NewGuid(),
            categoryCode,
            name,
            Text.TrimOrNull(description),
            synList,
            posList,
            negList,
            incList,
            excList,
            scopeList,
            enabled,
            displayOrder);
    }

    /// <summary>
    /// Updates the problem details.
    /// </summary>
    public void Update(
        string? name = null,
        string? description = null,
        IEnumerable<string>? synonyms = null,
        IEnumerable<string>? positiveExamples = null,
        IEnumerable<string>? negativeExamples = null,
        IEnumerable<string>? inclusions = null,
        IEnumerable<string>? exclusions = null,
        IEnumerable<string>? productScopes = null,
        int? displayOrder = null)
    {
        if (name is not null)
        {
            if (!Text.IsValid(name, 1, 200))
                throw new DomainException("catalog_problem_name_invalid", "Name must be 1-200 characters.");
            Name = name;
        }

        if (description is not null)
        {
            if (!Text.HasMaxLength(description, 2000))
                throw new DomainException("catalog_problem_description_invalid", "Description must be at most 2000 characters.");
            Description = Text.TrimOrNull(description);
        }

        if (synonyms is not null)
        {
            var list = synonyms.Where(s => Text.IsValid(s, 1, 200)).ToImmutableList();
            if (list.Count != list.Distinct(StringComparer.OrdinalIgnoreCase).Count())
                throw new DomainException("catalog_problem_synonyms_duplicate", "Synonyms must be unique (case-insensitive).");
            Synonyms = list;
        }

        if (positiveExamples is not null)
        {
            var list = positiveExamples.Where(s => Text.IsValid(s, 1, 1000)).ToImmutableList();
            if (list.Count != list.Distinct(StringComparer.OrdinalIgnoreCase).Count())
                throw new DomainException("catalog_problem_positive_duplicate", "Positive examples must be unique (case-insensitive).");
            PositiveExamples = list;
        }

        if (negativeExamples is not null)
        {
            var list = negativeExamples.Where(s => Text.IsValid(s, 1, 1000)).ToImmutableList();
            if (list.Count != list.Distinct(StringComparer.OrdinalIgnoreCase).Count())
                throw new DomainException("catalog_problem_negative_duplicate", "Negative examples must be unique (case-insensitive).");
            NegativeExamples = list;
        }

        // Check positive/negative overlap after updates
        var overlap = PositiveExamples.Intersect(NegativeExamples, StringComparer.OrdinalIgnoreCase).Any();
        if (overlap)
            throw new DomainException("catalog_problem_example_overlap", "Positive and negative examples must not overlap.");

        if (inclusions is not null)
        {
            var list = inclusions.Where(s => Text.IsValid(s, 1, 200)).ToImmutableList();
            Inclusions = list;
        }

        if (exclusions is not null)
        {
            var list = exclusions.Where(s => Text.IsValid(s, 1, 200)).ToImmutableList();
            Exclusions = list;
        }

        if (productScopes is not null)
        {
            var list = productScopes.Where(s => Text.IsValid(s, 1, 100)).ToImmutableList();
            ProductScopes = list;
        }

        if (displayOrder.HasValue)
        {
            DisplayOrder = displayOrder.Value;
        }

        Version++;
    }

    /// <summary>
    /// Enables or disables this problem.
    /// </summary>
    public void SetEnabled(bool enabled)
    {
        if (Enabled != enabled)
        {
            Enabled = enabled;
            Version++;
        }
    }

    /// <summary>
    /// Checks if this problem applies to a given product scope.
    /// </summary>
    public bool AppliesToProduct(string? productScope)
    {
        if (string.IsNullOrWhiteSpace(productScope) || ProductScopes.Count == 0)
            return true;

        return ProductScopes.Contains(productScope, StringComparer.OrdinalIgnoreCase);
    }
}