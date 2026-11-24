using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Domain.Contacts;

namespace LozefMesageCatalogService.Adapter.Infrastructure.AI;

/// <summary>
/// Deterministic classifier for development and tests. Never calls the network and is forbidden in
/// production by configuration validation. It does not prove real model accuracy.
///
/// Mirrors the multidepartmental acceptance catalog (scripts/data/catalog.seed.json):
/// finance (duplicate charge / missing payment / chargeback), support (IAM vs portal by context)
/// and cancellation by product. Priorities vary per problem; finance is not blanket-high.
/// Negated intents ("não quero cancelar") fall back to review instead of being classified.
/// </summary>
public sealed class FixtureMessageClassifier : IMessageClassifier
{
    public Task<ClassificationResult> ClassifyAsync(
        Contact contact, IReadOnlyCollection<string> availableCategories, CancellationToken ct)
    {
        var text = Normalize(contact.Content);
        var enabled = new HashSet<string>(availableCategories, StringComparer.OrdinalIgnoreCase);

        ClassificationResult? result = null;

        // Finance: duplicate charge (high) before the generic finance terms.
        if (enabled.Contains("FIN") && HasAny(text, "duas vezes", "duplicad", "dobr", "2x", "2 x", "dupla cobranca")
            && HasAny(text, "cobr", "fatura", "boleto", "cartao", "pix", "extrato"))
        {
            result = new ClassificationResult(false, "FIN", Priority.High, "cobrança duplicada", null);
        }
        // Finance: missing payment / invoice never arrived (normal).
        else if (enabled.Contains("FIN") && HasAny(text, "nao recebi", "nao chegou", "faltando", "sem cobranca", "sem fatura", "nao apareceu")
            && HasAny(text, "cobranca", "fatura", "boleto", "extrato"))
        {
            result = new ClassificationResult(false, "FIN", Priority.Normal, "pagamento ausente", null);
        }
        // Finance: chargeback / refund (normal).
        else if (enabled.Contains("FIN") && HasAny(text, "estorno", "estornar", "reembolso", "chargeback", "devolver dinheiro"))
        {
            result = new ClassificationResult(false, "FIN", Priority.Normal, "estorno", null);
        }
        // Support: IAM is explicit by context (identity/SSO/MFA); portal is the complement.
        else if (enabled.Contains("SUP") && HasAny(text, "iam", "sso", "mfa", "identidade", "autenticacao corporativa")
            && !HasAny(text, "portal", "aplicativo", "app do cliente", "site do cliente"))
        {
            result = new ClassificationResult(false, "SUP", Priority.Normal, "acesso IAM", null);
        }
        else if (enabled.Contains("SUP") && HasAny(text, "portal", "aplicativo", "app", "site", "website")
            && HasAny(text, "entrar", "login", "senha", "acess", "erro", "nao abre", "nao carrega"))
        {
            result = new ClassificationResult(false, "SUP", Priority.Normal, "acesso portal", null);
        }
        // Cancellation by product: explicit cancel intent, never a negation/downgrade.
        else if (enabled.Contains("CANC") && HasAny(text, "cancelar", "cancelamento", "encerrar", "desativar", "nao quero mais")
            && HasAny(text, "plano", "assinatura", "produto", "servico", "contrato", "premium", "basic", "enterprise")
            && !HasAny(text, "nao quero cancelar", "nao cancelar", "manter", "downgrade", "mudar de plano", "trocar de plano"))
        {
            result = new ClassificationResult(false, "CANC", Priority.Normal, "cancelamento por produto", null);
        }

        // Anything ambiguous, unknown or negated requires human review; never invent a category.
        return Task.FromResult(result ?? ClassificationResult.Review("classification_inconclusive"));
    }

    private static string Normalize(string value)
    {
        var lowered = value.ToLowerInvariant();
        var decomposed = lowered.Normalize(System.Text.NormalizationForm.FormD);
        var builder = new System.Text.StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch) != System.Globalization.UnicodeCategory.NonSpacingMark)
                builder.Append(ch);
        }
        return builder.ToString().Normalize(System.Text.NormalizationForm.FormC);
    }

    private static bool HasAny(string text, params string[] terms) =>
        terms.Any(term => text.Contains(term, StringComparison.Ordinal));
}

/// <summary>Wraps a classifier with a deterministic failure scenario, used for resilience tests.</summary>
public sealed class ScriptedClassifier(IMessageClassifier inner, Func<Contact, Exception?> failure) : IMessageClassifier
{
    public Task<ClassificationResult> ClassifyAsync(Contact contact, IReadOnlyCollection<string> availableCategories, CancellationToken ct)
    {
        var ex = failure(contact);
        if (ex is not null) throw ex;
        return inner.ClassifyAsync(contact, availableCategories, ct);
    }
}

/// <summary>
/// Named fixture scenarios for resilience and contract tests. They inject transport/parse failures
/// instead of pretending the model produced them. Never used in production (Fixture mode only).
/// </summary>
public static class FixtureClassifierScenarios
{
    public static IMessageClassifier Review(IMessageClassifier inner) =>
        new ScriptedClassifier(inner, _ => new ReviewedException("fixture: forced review"));

    public static IMessageClassifier RateLimited(IMessageClassifier inner) =>
        new ScriptedClassifier(inner, _ => new TransientAiException("fixture: HTTP 429 rate limited"));

    public static IMessageClassifier Timeout(IMessageClassifier inner) =>
        new ScriptedClassifier(inner, _ => new TransientAiException("fixture: timeout"));

    public static IMessageClassifier InvalidSchema(IMessageClassifier inner) =>
        new ScriptedClassifier(inner, _ => new PermanentAiException("fixture: invalid tool schema"));
}

internal sealed class ReviewedException(string message) : Exception(message);

public sealed class ClassifierFactory(
    IServiceProvider provider,
    Microsoft.Extensions.Configuration.IConfiguration configuration,
    Microsoft.Extensions.Logging.ILogger<ClassifierFactory> logger) : IMessageClassifier
{
    private IMessageClassifier? _resolved;

    public Task<ClassificationResult> ClassifyAsync(Contact contact, IReadOnlyCollection<string> availableCategories, CancellationToken ct)
    {
        _resolved ??= Resolve();
        return _resolved.ClassifyAsync(contact, availableCategories, ct);
    }

    private IMessageClassifier Resolve()
    {
        var mode = configuration["AI:Mode"] ?? "Fixture";
        if (string.Equals(mode, "Fixture", StringComparison.OrdinalIgnoreCase))
        {
            logger.LogInformation("Using fixture AI classifier (development only).");
            return provider.GetRequiredService<FixtureMessageClassifier>();
        }

        return provider.GetRequiredService<OpenAiCompatibleMessageClassifier>();
    }
}