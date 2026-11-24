using System.Collections.Immutable;
using LozefMessageCatalogService.Core.Domain.Common;

namespace LozefMessageCatalogService.Core.Domain.Classification;

public sealed class CatalogProblem : Entity
{
    public Guid Id { get; private set; }
    public string CategoryCode { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public IReadOnlyList<string> Synonyms { get; private set; } = [];
    public IReadOnlyList<string> PositiveExamples { get; private set; } = [];
    public IReadOnlyList<string> NegativeExamples { get; private set; } = [];
    public IReadOnlyList<string> Inclusions { get; private set; } = [];
    public IReadOnlyList<string> Exclusions { get; private set; } = [];
    public IReadOnlyList<string> ProductScopes { get; private set; } = [];
    public bool Enabled { get; private set; }
    public int DisplayOrder { get; private set; }
    private CatalogProblem() { }

    public static CatalogProblem Create(string categoryCode, string name, string? description,
        IEnumerable<string>? synonyms = null, IEnumerable<string>? positiveExamples = null,
        IEnumerable<string>? negativeExamples = null, IEnumerable<string>? inclusions = null,
        IEnumerable<string>? exclusions = null, IEnumerable<string>? productScopes = null,
        bool enabled = true, int displayOrder = 0)
    {
        if (!Text.IsValid(categoryCode, 1, 50) || !Text.IsValid(name, 1, 200) || !Text.HasMaxLength(description, 2000))
            throw new DomainException("catalog_problem_invalid", "Invalid category, name or description.");
        var value = new CatalogProblem
        {
            Id = Guid.NewGuid(), CategoryCode = categoryCode, Name = name, Description = Text.TrimOrNull(description),
            Synonyms = ValidateList(synonyms, 200), PositiveExamples = ValidateList(positiveExamples, 1000),
            NegativeExamples = ValidateList(negativeExamples, 1000), Inclusions = ValidateList(inclusions, 200),
            Exclusions = ValidateList(exclusions, 200), ProductScopes = ValidateList(productScopes, 100),
            Enabled = enabled, DisplayOrder = displayOrder, Version = 1
        };
        if (value.PositiveExamples.Intersect(value.NegativeExamples, StringComparer.OrdinalIgnoreCase).Any())
            throw new DomainException("catalog_problem_example_overlap", "Positive and negative examples must not overlap.");
        return value;
    }

    public void Update(string? name = null, string? description = null, IEnumerable<string>? synonyms = null,
        IEnumerable<string>? positiveExamples = null, IEnumerable<string>? negativeExamples = null,
        IEnumerable<string>? inclusions = null, IEnumerable<string>? exclusions = null,
        IEnumerable<string>? productScopes = null, int? displayOrder = null)
    {
        // Validate the entire proposed value before touching this entity.
        var value = Create(CategoryCode, name ?? Name, description ?? Description, synonyms ?? Synonyms,
            positiveExamples ?? PositiveExamples, negativeExamples ?? NegativeExamples, inclusions ?? Inclusions,
            exclusions ?? Exclusions, productScopes ?? ProductScopes, Enabled, displayOrder ?? DisplayOrder);
        Name = value.Name; Description = value.Description; Synonyms = value.Synonyms;
        PositiveExamples = value.PositiveExamples; NegativeExamples = value.NegativeExamples;
        Inclusions = value.Inclusions; Exclusions = value.Exclusions; ProductScopes = value.ProductScopes;
        DisplayOrder = value.DisplayOrder; Version++;
    }

    private static ImmutableList<string> ValidateList(IEnumerable<string>? values, int maxLength)
    {
        var list = (values ?? []).ToImmutableList();
        if (list.Any(s => !Text.IsValid(s, 1, maxLength)) || list.Count != list.Distinct(StringComparer.OrdinalIgnoreCase).Count())
            throw new DomainException("catalog_problem_list_invalid", "Entries must be valid, nonblank and unique.");
        return list;
    }

    public void SetEnabled(bool enabled) { if (Enabled != enabled) { Enabled = enabled; Version++; } }
    public bool AppliesToProduct(string? productScope) => string.IsNullOrWhiteSpace(productScope) || ProductScopes.Count == 0 || ProductScopes.Contains(productScope, StringComparer.OrdinalIgnoreCase);
}
