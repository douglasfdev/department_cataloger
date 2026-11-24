using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Domain.Common;

namespace LozefMessageCatalogService.Core.Application.Policies;

/// <summary>
/// Deterministic text normalizer for catalog search/comparison.
/// NEVER modifies original text or contentHash used for idempotency.
/// Policy version is tracked for cache invalidation and audit.
/// Does not impose product-specific words in code (config-driven).
/// </summary>
public sealed class CatalogTextNormalizer : ITextNormalizer
{
    private readonly NormalizationPolicy _policy;
    private readonly HashSet<string> _protectedTerms;

    public CatalogTextNormalizer(NormalizationPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        new CatalogNormalizationOptions { PolicyVersion = policy.Version, ProtectedTerms = policy.ProtectedTerms }.Validate();
        _policy = policy with { ProtectedTerms = Array.AsReadOnly(policy.ProtectedTerms.ToArray()) };
        _protectedTerms = new HashSet<string>(
            policy.ProtectedTerms.Select(t => policy.RemoveDiacritics ? RemoveDiacritics(t) : t.Normalize(NormalizationForm.FormC)),
            StringComparer.OrdinalIgnoreCase);
    }

    /// <inheritdoc />
    public NormalizedText Normalize(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return new NormalizedText(text, string.Empty, _policy.Version);

        var original = text;
        var normalized = text.Normalize(NormalizationForm.FormC);

        // Apply normalization steps in deterministic order
        if (_policy.Lowercase)
            normalized = normalized.ToLowerInvariant();

        if (_policy.RemoveDiacritics)
            normalized = RemoveDiacritics(normalized);

        if (_policy.RemovePunctuation)
            normalized = RemovePunctuation(normalized, _protectedTerms);

        if (_policy.CollapseWhitespace)
            normalized = CollapseWhitespace(normalized);

        return new NormalizedText(original, normalized.Trim(), _policy.Version);
    }

    /// <inheritdoc />
    public NormalizationPolicy GetPolicy() => _policy;

    private static string RemoveDiacritics(string text)
    {
        var normalized = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(normalized.Length);

        foreach (var c in normalized)
        {
            var unicodeCategory = CharUnicodeInfo.GetUnicodeCategory(c);
            if (unicodeCategory != UnicodeCategory.NonSpacingMark)
                sb.Append(c);
        }

        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    private static string CollapseWhitespace(string text)
    {
        return Regex.Replace(text, @"\s+", " ");
    }

    private static string RemovePunctuation(string text, HashSet<string> protectedTerms)
    {
        // Scan spans instead of inserting sentinels that punctuation removal could corrupt.
        var terms = protectedTerms.OrderByDescending(t => t.Length).ThenBy(t => t, StringComparer.Ordinal).ToArray();
        var sb = new StringBuilder(text.Length);
        for (var index = 0; index < text.Length;)
        {
            var term = terms.FirstOrDefault(t => t.Length > 0 &&
                text.AsSpan(index).StartsWith(t, StringComparison.OrdinalIgnoreCase));
            if (term is not null)
            {
                sb.Append(text.AsSpan(index, term.Length));
                index += term.Length;
                continue;
            }

            var rune = Rune.GetRuneAt(text, index);
            var category = Rune.GetUnicodeCategory(rune);
            if (Rune.IsLetterOrDigit(rune) || Rune.IsWhiteSpace(rune) ||
                category is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark)
                sb.Append(rune.ToString());
            else
                sb.Append(' '); // punctuation separates words; never concatenate unrelated tokens
            index += rune.Utf16SequenceLength;
        }
        return sb.ToString();
    }
}

/// <summary>
/// Validated options for catalog text normalization.</summary>
public sealed class CatalogNormalizationOptions
{
    /// <summary>Policy version (must match CatalogOptions.NormalizationPolicyVersion).</summary>
    public string PolicyVersion { get; set; } = "1.0";

    /// <summary>Convert to lowercase.</summary>
    public bool Lowercase { get; set; } = true;

    /// <summary>Remove diacritics (accents).</summary>
    public bool RemoveDiacritics { get; set; } = true;

    /// <summary>Collapse multiple whitespace to single space.</summary>
    public bool CollapseWhitespace { get; set; } = true;

    /// <summary>Remove punctuation (keep alphanumeric and whitespace).</summary>
    public bool RemovePunctuation { get; set; } = true;

    /// <summary>Terms that should NOT be normalized (case-insensitive).</summary>
    public IReadOnlyList<string> ProtectedTerms { get; set; } = [];

    /// <summary>
    /// Creates a NormalizationPolicy from these options.
    /// </summary>
    public NormalizationPolicy ToPolicy() => new(
        Version: PolicyVersion,
        Lowercase: Lowercase,
        RemoveDiacritics: RemoveDiacritics,
        CollapseWhitespace: CollapseWhitespace,
        RemovePunctuation: RemovePunctuation,
        ProtectedTerms: ProtectedTerms);

    /// <summary>
    /// Validates the options.
    /// </summary>
    public void Validate()
    {
        if (!Text.IsValid(PolicyVersion, 1, 50))
            throw new InvalidOperationException("PolicyVersion must be 1-50 characters.");

        foreach (var term in ProtectedTerms ?? [])
        {
            if (!Text.IsValid(term, 1, 100))
                throw new InvalidOperationException($"Protected term '{term}' must be 1-100 characters.");
        }

        var duplicates = ProtectedTerms?
            .GroupBy(t => t, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToList();

        if (duplicates?.Count > 0)
            throw new InvalidOperationException($"Duplicate protected terms (case-insensitive): {string.Join(", ", duplicates)}");
    }
}