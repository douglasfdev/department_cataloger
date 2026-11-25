using Asp.Versioning;
using LozefMessageCatalogService.Core.Application.Ports;
using Microsoft.AspNetCore.Mvc;

namespace LozefMessageCatalogService.Adapter.WebAPI.Controllers;

/// <summary>
/// Minimal chat simulator context. Serves the demo page and validates that a real AI provider is
/// configured before the page sends synthetic contacts.
/// </summary>
[ApiController]
[Route("api/v{version:apiVersion}/simulator")]
[ApiVersion("1.0")]
[Produces("application/json")]
[Tags("Simulator")]
public sealed class SimulatorController : ApiControllerBase
{
    private readonly IConfiguration _configuration;

    public SimulatorController(IIdentityProvider identityProvider, IConfiguration configuration)
        : base(identityProvider)
    {
        _configuration = configuration;
    }

    /// <summary>
    /// Returns the simulator context: whether the demo runs against a real provider and which
    /// isolated dispatch target is used. 503 when the real provider is not configured.
    /// </summary>
    [HttpGet("context")]
    [ProducesResponseType<SimulatorContextResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public ActionResult<SimulatorContextResponse> GetContext()
    {
        var identity = CurrentIdentity;

        var mode = _configuration["AI:Mode"] ?? "Fixture";
        var endpoint = _configuration["AI:OpenAiCompatible:Endpoint"];
        var model = _configuration["AI:OpenAiCompatible:Model"];

        var realProviderConfigured =
            string.Equals(mode, "OpenAiCompatible", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(endpoint)
            && !string.IsNullOrWhiteSpace(model);

        if (!realProviderConfigured)
        {
            return Problem(
                "demo_real_provider_unavailable",
                "Real AI provider not configured",
                StatusCodes.Status503ServiceUnavailable,
                "The demo requires AI:Mode=OpenAiCompatible with endpoint and model. The fixture is not accepted for the demonstration.");
        }

        return Ok(new SimulatorContextResponse(
            SessionSubject: identity.SubjectId,
            AiMode: "real",
            DemoEnvironment: true,
            SyntheticOnly: true,
            DispatchTarget: "isolatedDepartmentInbox",
            RealProviderConfigured: true));
    }
}

/// <summary>Simulator context returned to the browser.</summary>
public sealed record SimulatorContextResponse(
    string SessionSubject,
    string AiMode,
    bool DemoEnvironment,
    bool SyntheticOnly,
    string DispatchTarget,
    bool RealProviderConfigured);