using System.Diagnostics;

namespace LozefMessageCatalogService.Adapter.WebAPI.Infrastructure.Telemetry;

/// <summary>
/// Centralized ActivitySource for the WebAPI adapter.
/// </summary>
public static class ActivitySources
{
    public const string Name = "LozefMessageCatalogService.WebAPI";
    public static readonly ActivitySource Instance = new(Name, "1.0.0");
}