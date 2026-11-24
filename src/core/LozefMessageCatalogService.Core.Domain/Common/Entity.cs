namespace LozefMessageCatalogService.Core.Domain.Common;

/// <summary>Base marker for entities that carry an identity and optimistic version.</summary>
public abstract class Entity
{
    public ulong Version { get; protected set; }
}

/// <summary>Small helper for string/text validation independent of framework.</summary>
public static class Text
{
    public static bool IsValid(string? value, int min, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        int len = value.Length;
        return len >= min && len <= max;
    }

    public static string? TrimOrNull(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public static bool HasMaxLength(string? value, int max)
        => value is null || value.Length <= max;
}

/// <summary>Domain-level validation/business rule failure carrying a stable error code.</summary>
public sealed class DomainException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}