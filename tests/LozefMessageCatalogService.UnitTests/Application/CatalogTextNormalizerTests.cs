using System.Security.Cryptography;
using System.Text;
using LozefMessageCatalogService.Core.Application.Policies;
using LozefMessageCatalogService.Core.Application.Ports;
using Xunit;

namespace LozefMessageCatalogService.UnitTests.Application;

public sealed class CatalogTextNormalizerTests
{
    [Theory]
    [InlineData("  AÇÃO\t negada!  ", "acao negada")]
    [InlineData("A\u0301ÇÃO", "acao")]
    [InlineData("um,dois", "um dois")]
    [InlineData("use C++ e .NET!", "use c++ e .net")]
    public void Normalizes_copy_without_changing_original_or_hash(string original, string expected)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(original));
        var normalizer = new CatalogTextNormalizer(new NormalizationPolicy("1.0", true, true, true, true, ["C++", ".NET"]));
        var result = normalizer.Normalize(original);
        Assert.Equal(expected, result.Normalized);
        Assert.Equal(original, result.Original);
        Assert.Equal(hash, SHA256.HashData(Encoding.UTF8.GetBytes(result.Original)));
        Assert.Equal("1.0", result.PolicyVersion);
        Assert.Equal(result.Normalized, normalizer.Normalize(result.Normalized).Normalized);
    }

    [Fact]
    public void Canonical_unicode_is_normalized_even_when_accents_are_preserved()
    {
        var normalizer = new CatalogTextNormalizer(new NormalizationPolicy("1.0", false, false, false, false, []));
        Assert.Equal("Á", normalizer.Normalize("A\u0301").Normalized);
    }

    [Fact]
    public void Protected_terms_preserve_case_when_lowercase_is_disabled()
    {
        var normalizer = new CatalogTextNormalizer(new NormalizationPolicy("1.0", false, false, true, true, ["C++"]));
        Assert.Equal("C++", normalizer.Normalize("C++!").Normalized);
    }
}
