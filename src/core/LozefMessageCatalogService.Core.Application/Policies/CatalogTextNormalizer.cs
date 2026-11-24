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
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
        _protectedTerms = new HashSet<string>(
            policy.ProtectedTerms?.Select(t => t.ToLowerInvariant()) ?? [],
            StringComparer.OrdinalIgnoreCase);
    }

    /// <inheritdoc />
    public NormalizedText Normalize(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return new NormalizedText(text, string.Empty, _policy.Version);

        var original = text;
        var normalized = text;

        // Apply normalization steps in deterministic order
        if (_policy.Lowercase)
            normalized = normalized.ToLowerInvariant();

        if (_policy.RemoveDiacritics)
            normalized = RemoveDiacritics(normalized);

        if (_policy.CollapseWhitespace)
            normalized = CollapseWhitespace(normalized);

        if (_policy.RemovePunctuation)
            normalized = RemovePunctuation(normalized, _protectedTerms);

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
        // Protect terms by temporarily replacing them
        var protectedMap = new Dictionary<string, string>();
        var protectedText = text;
        int placeholderIndex = 0;

        foreach (var term in protectedTerms.OrderByDescending(t => t.Length))
        {
            var placeholder = $"\u0001PROTECTED_{placeholderIndex++}\u0001";
            protectedMap[placeholder] = term;
            protectedText = protectedText.Replace(term, placeholder, StringComparison.OrdinalIgnoreCase);
        }

        // Remove punctuation (keep alphanumeric, whitespace, and our placeholders)
        var sb = new StringBuilder(protectedText.Length);
        foreach (var c in protectedText)
        {
            if (char.IsLetterOrDigit(c) || char.IsWhiteSpace(c) || c == '\u0001')
                sb.Append(c);
        }

        // Restore protected terms
        var result = sb.ToString();
        foreach (var kvp in protectedMap)
        {
            result = result.Replace(kvp.Key, kvp.Value);
        }

        return result;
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