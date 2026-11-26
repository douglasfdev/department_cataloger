using System.Diagnostics;
using LozefMesageCatalogService.Adapter.Infrastructure.Configuration;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Domain.Contacts;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Polly;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace LozefMesageCatalogService.Adapter.Infrastructure.AI;

/// <summary>
/// Decorator adding timeout, concurrency limiting and a circuit breaker around the AI classifier,
/// plus content-free telemetry. Permanent errors are not retried here.
/// </summary>
public sealed class ResilientMessageClassifier(
    IMessageClassifier inner,
    IOptions<AiOptions> options,
    IOptions<CatalogOptions> catalogOptions,
    ILogger<ResilientMessageClassifier> logger) : IMessageClassifier
{
    private readonly ResiliencePipeline _pipeline = BuildPipeline(options.Value.OpenAiCompatible, catalogOptions.Value);

    public async Task<ClassificationResult> ClassifyAsync(
        Contact contact, IReadOnlyCollection<string> availableCategories, CancellationToken ct)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            return await _pipeline.ExecuteAsync(
                async token => await inner.ClassifyAsync(contact, availableCategories, token), ct);
        }
        catch (BrokenCircuitException)
        {
            logger.LogWarning("AI circuit open; skipping call for contact {ContactId}.", contact.Id);
            throw new TransientAiException("AI circuit is open.");
        }
        catch (TimeoutRejectedException)
        {
            logger.LogWarning("AI call timed out for contact {ContactId}.", contact.Id);
            throw new TransientAiException("AI call timed out.");
        }
        finally
        {
            logger.LogInformation("AI classification attempt for {ContactId} took {Elapsed} ms.",
                contact.Id, stopwatch.ElapsedMilliseconds);
        }
    }

    private static ResiliencePipeline BuildPipeline(OpenAiCompatibleOptions opts, CatalogOptions catalog)
    {
        // The inner classifier runs a bounded tool loop that can issue MaxSearchCalls searches
        // plus one terminal call. The outer timeout must span the whole loop, otherwise it tears
        // down the pipeline while a round is still in flight.
        var rounds = Math.Max(1, catalog.MaxSearchCalls + 1);
        var totalTimeout = TimeSpan.FromSeconds((double)opts.TimeoutSeconds * rounds + 5);

        return new ResiliencePipelineBuilder()
            .AddTimeout(totalTimeout)
            .AddCircuitBreaker(new CircuitBreakerStrategyOptions
            {
                FailureRatio = 0.5,
                MinimumThroughput = 10,
                SamplingDuration = TimeSpan.FromSeconds(30),
                BreakDuration = TimeSpan.FromSeconds(30),
                ShouldHandle = new PredicateBuilder().Handle<TransientAiException>()
            })
            .Build();
    }
}