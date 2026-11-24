using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LozefMesageCatalogService.Adapter.Infrastructure.Security;

/// <summary>Opaque, signed cursor binding the last key and the filtered scope.</summary>
public sealed class CursorCodec(string secret)
{
    private readonly byte[] _key = SHA256.HashData(Encoding.UTF8.GetBytes(secret));

    public string Encode(CursorPayload payload)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(payload);
        var sig = HMACSHA256.HashData(_key, json);
        return $"{Base64Url(json)}.{Base64Url(sig)}";
    }

    public CursorPayload? TryDecode(string? cursor)
    {
        if (string.IsNullOrWhiteSpace(cursor)) return null;
        var parts = cursor.Split('.');
        if (parts.Length != 2) throw new InvalidOperationException("Invalid cursor.");
        var json = FromBase64Url(parts[0]);
        var sig = FromBase64Url(parts[1]);
        var expected = HMACSHA256.HashData(_key, json);
        if (!CryptographicOperations.FixedTimeEquals(sig, expected))
            throw new InvalidOperationException("Invalid cursor signature.");
        return JsonSerializer.Deserialize<CursorPayload>(json);
    }

    private static string Base64Url(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] FromBase64Url(string s)
    {
        s = s.Replace('-', '+').Replace('_', '/');
        switch (s.Length % 4)
        {
            case 2: s += "=="; break;
            case 3: s += "="; break;
        }
        return Convert.FromBase64String(s);
    }
}

public sealed record CursorPayload(DateTime ReceivedAt, Guid Id);