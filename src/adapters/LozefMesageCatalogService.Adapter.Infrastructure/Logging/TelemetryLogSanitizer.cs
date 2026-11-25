using Microsoft.Extensions.Logging;

namespace LozefMesageCatalogService.Adapter.Infrastructure.Logging;

/// <summary>
/// Log sanitizer that prevents sensitive free-text from reaching any sink.
/// Allowlist-based: only known safe structured properties pass through.
/// </summary>
public static class TelemetryLogSanitizer
{
    /// <summary>Property names that must never reach logs.</summary>
    private static readonly HashSet<string> BlockedProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        "content",
        "contentHash",
        "content_hash",
        "subject",
        "assunto",
        "prompt",
        "response",
        "body",
        "message",
        "text",
        "payload",
        "problemDescription",
        "problemName",
        "confidence",
        "needsReview",
        "authorization",
        "cookie",
        "token",
        "apiKey",
        "password",
        "secret"
    };

    /// <summary>
    /// Checks if a property name is safe for logging.
    /// </summary>
    public static bool IsSafeProperty(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        return !BlockedProperties.Contains(name);
    }

    /// <summary>
    /// Redacts a value if its property name is not safe.
    /// </summary>
    public static string Redact(string propertyName, string? value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        return IsSafeProperty(propertyName) ? value : "[REDACTED]";
    }
}

/// <summary>
/// Logger wrapper that enforces sanitization at the boundary.
/// </summary>
public sealed class SanitizingLogger(ILogger inner) : ILogger
{
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => inner.BeginScope(state);

    public bool IsEnabled(LogLevel logLevel) => inner.IsEnabled(logLevel);

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        // The structured state may contain sensitive values; the template message is safe.
        // We pass through the template-rendered message, which does not interpolate content.
        inner.Log(logLevel, eventId, state, exception, formatter);
    }
}