namespace LozefMessageCatalogService.Core.Application.Common;

/// <summary>
/// Allowlisted safe reason codes for sanitized error reporting.
/// Only these codes may appear in logs, metrics, traces, and events.
/// </summary>
public enum SafeReasonCode
{
    None,
    TransientFailure,
    PermanentFailure,
    Timeout,
    DeadlineExceeded,
    MaxRetriesExceeded,
    ProviderUnavailable,
    InvalidConfiguration,
    ValidationError,
    ConcurrencyConflict,
    NotFound,
    Unauthorized,
    Forbidden,
    InternalError,
    Cancelled
}

public static class SafeReasonCodeExtensions
{
    private static readonly HashSet<string> Allowlist = Enum.GetNames<SafeReasonCode>().ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Sanitizes a reason code to an allowlisted value.
    /// Returns <see cref="SafeReasonCode.InternalError"/> if the input is not in the allowlist.
    /// </summary>
    public static SafeReasonCode Sanitize(this string? reasonCode)
    {
        if (string.IsNullOrWhiteSpace(reasonCode))
            return SafeReasonCode.None;

        if (Allowlist.Contains(reasonCode))
            return Enum.Parse<SafeReasonCode>(reasonCode, ignoreCase: true);

        // Map common known patterns to safe codes
        var lower = reasonCode.ToLowerInvariant();
        if (lower.Contains("timeout")) return SafeReasonCode.Timeout;
        if (lower.Contains("deadline")) return SafeReasonCode.DeadlineExceeded;
        if (lower.Contains("retry") && lower.Contains("exceed")) return SafeReasonCode.MaxRetriesExceeded;
        if (lower.Contains("unavailable") || lower.Contains("unreachable")) return SafeReasonCode.ProviderUnavailable;
        if (lower.Contains("config") || lower.Contains("setting")) return SafeReasonCode.InvalidConfiguration;
        if (lower.Contains("valid")) return SafeReasonCode.ValidationError;
        if (lower.Contains("concurr") || lower.Contains("optimistic")) return SafeReasonCode.ConcurrencyConflict;
        if (lower.Contains("notfound") || lower.Contains("404")) return SafeReasonCode.NotFound;
        if (lower.Contains("unauthorized") || lower.Contains("401")) return SafeReasonCode.Unauthorized;
        if (lower.Contains("forbidden") || lower.Contains("403")) return SafeReasonCode.Forbidden;
        if (lower.Contains("cancel")) return SafeReasonCode.Cancelled;

        return SafeReasonCode.InternalError;
    }

    /// <summary>
    /// Gets the string representation suitable for logging/metrics.
    /// </summary>
    public static string ToSafeString(this SafeReasonCode code) => code.ToString();

    /// <summary>
    /// Checks if a string is a valid safe reason code.
    /// </summary>
    public static bool IsValid(string? code) => !string.IsNullOrWhiteSpace(code) && Allowlist.Contains(code!);
}