using System.Diagnostics;

namespace LozefMessageCatalogService.Core.Application.Telemetry;

/// <summary>
/// Centralized ActivitySource for the Core Application layer.
/// </summary>
public static class ActivitySources
{
    public const string Name = "LozefMessageCatalogService.Core";
    public static readonly ActivitySource Instance = new(Name, "1.0.0");
}