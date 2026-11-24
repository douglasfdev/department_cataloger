namespace LozefMessageCatalogService.Core.Domain.Common;

/// <summary>Typings (cannot depend on framework in domain)</summary>
public abstract record DomainPrimitive<T>(T Value) where T : notnull
{
    public static implicit operator T(DomainPrimitive<T> primitive) => primitive.Value;
    public override string ToString() => Value?.ToString() ?? string.Empty;
}

public static class DateTimeExtensions
{
    public static DateTime ToUtcNow() => DateTime.UtcNow;
}

public static class StringExtensions
{
    public static int LengthInCharacters(this string s) => s?.Length ?? 0;

    public static string TrimIfNotEmpty(this string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return s;
        return s.Trim();
    }

    public static bool IsValidText(this string s, int min = 1, int max = int.MaxValue)
    {
        if (string.IsNullOrWhiteSpace(s)) return false;
        int len = s.LengthInCharacters();
        return len >= min && len <= max;
    }
}

public static class GuidExtensions
{
    public static Guid Create() => Guid.NewGuid();
}