using Asp.Versioning;
using LozefMessageCatalogService.Adapter.WebAPI.Infrastructure;
using LozefMessageCatalogService.Core.Application.Ports;
using Microsoft.AspNetCore.Mvc;

namespace LozefMessageCatalogService.Adapter.WebAPI.Controllers;

/// <summary>
/// Operator-facing observability: trace evidence for a contact and aggregate indicators.
/// </summary>
[ApiController]
[Route("api/v{version:apiVersion}/operations")]
[ApiVersion("1.0")]
[Produces("application/json")]
[Tags("Operations")]
public sealed class OperationsController : ApiControllerBase
{
    private readonly IOperationalOccurrenceStore _occurrences;
    private readonly IOperationalIndicatorsQuery _indicators;

    public OperationsController(
        IIdentityProvider identityProvider,
        IOperationalOccurrenceStore occurrences,
        IOperationalIndicatorsQuery indicators)
        : base(identityProvider)
    {
        _occurrences = occurrences;
        _indicators = indicators;
    }

    /// <summary>
    /// Returns trace evidence (trace ids) observed for a contact. Operator only.
    /// </summary>
    [HttpGet("contacts/{id:guid}/telemetry")]
    [ProducesResponseType<ContactTelemetryResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ContactTelemetryResponse>> GetTelemetry(Guid id, CancellationToken ct)
    {
        EnsureOperator();

        var occurrences = await _occurrences.GetByContactAsync(id, 0, 500, ct);
        var traces = occurrences
            .Where(o => !string.IsNullOrWhiteSpace(o.TraceId))
            .GroupBy(o => o.TraceId!)
            .Select(g => new TraceEvidence(
                g.Key,
                g.FirstOrDefault(x => x.AttemptId is not null)?.AttemptId,
                $"https://localhost:16686/trace/{g.Key}"))
            .ToList();

        var status = traces.Count == 0 ? "unavailable" : "available";
        return Ok(new ContactTelemetryResponse(status, traces));
    }

    /// <summary>
    /// Aggregate operational indicators for a window (&lt;= 24h). Global operator only.
    /// </summary>
    [HttpGet("indicators")]
    [ProducesResponseType<OperationalIndicatorsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<OperationalIndicatorsResponse>> GetIndicators(
        [FromQuery] DateTime? from,
        [FromQuery] DateTime? to,
        CancellationToken ct)
    {
        EnsureOperator();

        var toUtc = to ?? DateTime.UtcNow;
        var fromUtc = from ?? toUtc.AddHours(-1);
        if (fromUtc >= toUtc || (toUtc - fromUtc) > TimeSpan.FromHours(24))
            return UnprocessableEntity(Problem("window_invalid", "Invalid window",
                StatusCodes.Status422UnprocessableEntity, "Window must be positive and at most 24 hours."));

        var data = await _indicators.GetAsync(fromUtc, toUtc, ct);

        return Ok(new OperationalIndicatorsResponse(
            data.From, data.To,
            new Dictionary<string, IndicatorValue>
            {
                ["received"] = new(data.Received, "count", "contacts"),
                ["classified"] = new(data.Classified, "count", "contacts"),
                ["failedAttempts"] = new(data.FailedAttempts, "count", "attempts"),
                ["retryAttempts"] = new(data.RetryAttempts, "count", "attempts"),
                ["averageStageDurationSeconds"] = new((long)data.AverageStageDurationSeconds, "seconds", "average")
            }));
    }
}

public sealed record ContactTelemetryResponse(string EvidenceStatus, IReadOnlyList<TraceEvidence> Traces);

public sealed record TraceEvidence(string TraceId, Guid? AttemptId, string ViewerPath);

public sealed record IndicatorValue(long Value, string Unit, string Dimension);

public sealed record OperationalIndicatorsResponse(
    DateTime From,
    DateTime To,
    IReadOnlyDictionary<string, IndicatorValue> Indicators);