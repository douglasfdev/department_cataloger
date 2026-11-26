using LozefMessageCatalogService.Adapter.WebAPI.Contracts;
using LozefMessageCatalogService.Core.Application.Ports;
using Microsoft.AspNetCore.Mvc;

namespace LozefMessageCatalogService.Adapter.WebAPI.Endpoints;

public static class AiMetricsEndpoints
{
    public static IEndpointRouteBuilder MapAiMetricsEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/metrics/ai")
            .WithTags("AI Metrics")
            .AllowAnonymous();

        group.MapGet("/classification", GetClassificationMetricsAsync)
            .Produces<AiClassificationMetricsResponse>();

        group.MapGet("/classification/summary", GetClassificationSummaryAsync)
            .Produces<AiClassificationSummaryResponse>();

        return app;
    }

    private static async Task<IResult> GetClassificationMetricsAsync(
        [FromServices] IAiMetricsQuery metricsQuery,
        [FromQuery] DateTime? from,
        [FromQuery] DateTime? to,
        CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var toUtc = to ?? now;
        var fromUtc = from ?? toUtc.AddHours(-24);

        if (fromUtc >= toUtc)
            return Results.BadRequest(new { error = "invalid_range", message = "from must be before to" });

        var metrics = await metricsQuery.GetAsync(fromUtc, toUtc, ct);
        return Results.Ok(AiClassificationMetricsResponse.FromMetrics(metrics));
    }

    private static async Task<IResult> GetClassificationSummaryAsync(
        [FromServices] IAiMetricsQuery metricsQuery,
        [FromQuery] DateTime? from,
        [FromQuery] DateTime? to,
        CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var toUtc = to ?? now;
        var fromUtc = from ?? toUtc.AddHours(-24);

        if (fromUtc >= toUtc)
            return Results.BadRequest(new { error = "invalid_range", message = "from must be before to" });

        var metrics = await metricsQuery.GetAsync(fromUtc, toUtc, ct);
        return Results.Ok(AiClassificationSummaryResponse.FromMetrics(metrics));
    }
}