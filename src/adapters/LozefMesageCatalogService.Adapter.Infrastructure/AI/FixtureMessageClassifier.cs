using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Domain.Contacts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LozefMesageCatalogService.Adapter.Infrastructure.AI;

/// <summary>
/// Deterministic classifier for development and tests. Never calls the network and is forbidden in
/// production by configuration validation. It does not prove real model accuracy.
/// </summary>
public sealed class FixtureMessageClassifier : IMessageClassifier
{
    public Task<ClassificationResult> ClassifyAsync(Contact contact, IReadOnlyCollection<string> availableCategories, CancellationToken ct)
    {
        var text = contact.Content.ToLowerInvariant();

        if (text.Contains("cobr") && (text.Contains("duas") || text.Contains("duplicad")))
        {
            return Task.FromResult(new ClassificationResult(
                NeedsReview: false, CategoryCode: "financeiro", Priority: Priority.High,
                Subject: "cobrança duplicada", ReviewReason: null));
        }

        if (text.Contains("senha") || text.Contains("login") || text.Contains("acesso"))
        {
            return Task.FromResult(new ClassificationResult(
                NeedsReview: false, CategoryCode: "suporte", Priority: Priority.Normal,
                Subject: "acesso à conta", ReviewReason: null));
        }

        // Ambiguous -> manual review.
        return Task.FromResult(ClassificationResult.Review("classification_inconclusive"));
    }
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

public sealed class ClassifierFactory(
    IServiceProvider provider,
    Microsoft.Extensions.Configuration.IConfiguration configuration,
    ILogger<ClassifierFactory> logger) : IMessageClassifier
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