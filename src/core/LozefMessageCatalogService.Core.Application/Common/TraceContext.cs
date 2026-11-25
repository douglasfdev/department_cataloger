namespace LozefMessageCatalogService.Core.Application.Common;

/// <summary>
/// Metadata holder for W3C trace context propagation (framework-agnostic).
/// </summary>
public sealed record TraceContext
{
    public string? TraceParent { get; init; }
    public string? TraceState { get; init; }
    public string? TraceId { get; init; }
    public string? SpanId { get; init; }

    public static TraceContext Empty => new();

    /// <summary>
    /// Creates a trace context from a W3C <c>traceparent</c> and optional <c>tracestate</c>.
    /// </summary>
    public static TraceContext FromTraceParent(string? traceParent, string? traceState = null)
    {
        return new TraceContext
        {
            TraceParent = traceParent,
            TraceState = traceState,
            TraceId = ExtractTraceId(traceParent),
            SpanId = ExtractSpanId(traceParent)
        };
    }

    /// <summary>
    /// Creates a trace context from an arbitrary header dictionary (adapter-provided).
    /// </summary>
    public static TraceContext FromHeaders(IReadOnlyDictionary<string, string?> headers)
    {
        headers.TryGetValue("traceparent", out var traceParent);
        headers.TryGetValue("tracestate", out var traceState);
        return FromTraceParent(traceParent, traceState);
    }

    private static string? ExtractTraceId(string? traceParent)
    {
        if (string.IsNullOrWhiteSpace(traceParent)) return null;
        // traceparent format: version-trace-id-span-id-flags
        var parts = traceParent.Split('-');
        return parts.Length >= 2 ? parts[1] : null;
    }

    private static string? ExtractSpanId(string? traceParent)
    {
        if (string.IsNullOrWhiteSpace(traceParent)) return null;
        var parts = traceParent.Split('-');
        return parts.Length >= 3 ? parts[2] : null;
    }
}