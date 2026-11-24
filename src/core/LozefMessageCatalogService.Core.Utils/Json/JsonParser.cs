using System.Text.Json;
using System.Text.Json.Serialization;

namespace LozefMessageCatalogService.Core.Utils.Json;

/// <summary>
/// Generic JSON parser utilities using System.Text.Json.
/// Provides type-safe deserialization with configurable options.
/// </summary>
public static class JsonParser
{
    /// <summary>
    /// Default JSON serializer options: camelCase, ignore nulls, allow trailing commas.
    /// </summary>
    public static readonly JsonSerializerOptions DefaultOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        Converters =
        {
            new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)
        }
    };

    /// <summary>
    /// Strict options: throws on unknown properties, requires exact matches.
    /// </summary>
    public static readonly JsonSerializerOptions StrictOptions = new(DefaultOptions)
    {
        PropertyNameCaseInsensitive = false
    };

    /// <summary>
    /// Lenient options: case-insensitive, ignores unknown properties.
    /// </summary>
    public static readonly JsonSerializerOptions LenientOptions = new(DefaultOptions)
    {
        PropertyNameCaseInsensitive = true
    };

    /// <summary>
    /// Deserializes JSON string to type T using default options.
    /// </summary>
    /// <typeparam name="T">Target type.</typeparam>
    /// <param name="json">JSON string.</param>
    /// <param name="options">Optional custom options.</param>
    /// <returns>Deserialized object of type T.</returns>
    /// <exception cref="JsonException">Thrown when JSON is invalid or cannot be deserialized to T.</exception>
    public static T Parse<T>(string json, JsonSerializerOptions? options = null)
        => JsonSerializer.Deserialize<T>(json, options ?? DefaultOptions)
           ?? throw new JsonException($"Deserialization returned null for type {typeof(T).Name}.");

    /// <summary>
    /// Tries to deserialize JSON string to type T using default options.
    /// </summary>
    /// <typeparam name="T">Target type.</typeparam>
    /// <param name="json">JSON string.</param>
    /// <param name="result">Deserialized object if successful.</param>
    /// <param name="options">Optional custom options.</param>
    /// <returns>True if deserialization succeeded, false otherwise.</returns>
    public static bool TryParse<T>(string json, out T? result, JsonSerializerOptions? options = null)
    {
        try
        {
            result = Parse<T>(json, options);
            return true;
        }
        catch (JsonException)
        {
            result = default;
            return false;
        }
    }

    /// <summary>
    /// Deserializes JSON string to type T using a custom selector function.
    /// Useful when you need to transform the JSON before deserialization or
    /// when the target type requires constructor parameters not present in JSON.
    /// </summary>
    /// <typeparam name="T">Target type.</typeparam>
    /// <param name="json">JSON string.</param>
    /// <param name="selector">Function that takes a JsonElement and returns T.</param>
    /// <param name="options">Optional custom options.</param>
    /// <returns>Deserialized object of type T.</returns>
    public static T ParseWith<T>(string json, Func<JsonElement, T> selector, JsonSerializerOptions? options = null)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip
        });
        return selector(document.RootElement);
    }

    /// <summary>
    /// Tries to deserialize JSON string to type T using a custom selector function.
    /// </summary>
    /// <typeparam name="T">Target type.</typeparam>
    /// <param name="json">JSON string.</param>
    /// <param name="selector">Function that takes a JsonElement and returns T.</param>
    /// <param name="result">Deserialized object if successful.</param>
    /// <param name="options">Optional custom options.</param>
    /// <returns>True if deserialization succeeded, false otherwise.</returns>
    public static bool TryParseWith<T>(string json, Func<JsonElement, T> selector, out T? result, JsonSerializerOptions? options = null)
    {
        try
        {
            result = ParseWith(json, selector, options);
            return true;
        }
        catch (JsonException)
        {
            result = default;
            return false;
        }
    }

    /// <summary>
    /// Serializes an object to JSON string using default options.
    /// </summary>
    /// <typeparam name="T">Object type.</typeparam>
    /// <param name="value">Object to serialize.</param>
    /// <param name="options">Optional custom options.</param>
    /// <returns>JSON string.</returns>
    public static string Serialize<T>(T value, JsonSerializerOptions? options = null)
        => JsonSerializer.Serialize(value, options ?? DefaultOptions);

    /// <summary>
    /// Serializes an object to UTF-8 byte array using default options.
    /// </summary>
    /// <typeparam name="T">Object type.</typeparam>
    /// <param name="value">Object to serialize.</param>
    /// <param name="options">Optional custom options.</param>
    /// <returns>UTF-8 encoded JSON bytes.</returns>
    public static byte[] SerializeToUtf8Bytes<T>(T value, JsonSerializerOptions? options = null)
        => JsonSerializer.SerializeToUtf8Bytes(value, options ?? DefaultOptions);
}

/// <summary>
/// Extension methods for JsonElement to simplify common parsing patterns.
/// </summary>
public static class JsonElementExtensions
{
    /// <summary>
    /// Gets a property value as T, or default if property doesn't exist or is null.
    /// </summary>
    public static T? GetPropertyOrDefault<T>(this JsonElement element, string propertyName, JsonSerializerOptions? options = null)
    {
        if (!element.TryGetProperty(propertyName, out var property) || property.ValueKind == JsonValueKind.Null)
            return default;

        return property.Deserialize<T>(options ?? JsonParser.DefaultOptions);
    }

    /// <summary>
    /// Gets a property value as T using a custom selector, or default if property doesn't exist or is null.
    /// </summary>
    public static T? GetPropertyOrDefault<T>(this JsonElement element, string propertyName, Func<JsonElement, T> selector)
    {
        if (!element.TryGetProperty(propertyName, out var property) || property.ValueKind == JsonValueKind.Null)
            return default;

        return selector(property);
    }

    /// <summary>
    /// Gets a required property value as T, throws if property doesn't exist or is null.
    /// </summary>
    public static T GetRequiredProperty<T>(this JsonElement element, string propertyName, JsonSerializerOptions? options = null)
    {
        if (!element.TryGetProperty(propertyName, out var property))
            throw new JsonException($"Required property '{propertyName}' not found.");

        if (property.ValueKind == JsonValueKind.Null)
            throw new JsonException($"Required property '{propertyName}' is null.");

        return property.Deserialize<T>(options ?? JsonParser.DefaultOptions)
               ?? throw new JsonException($"Required property '{propertyName}' deserialized to null.");
    }

    /// <summary>
    /// Gets a required property value using a custom selector.
    /// </summary>
    public static T GetRequiredProperty<T>(this JsonElement element, string propertyName, Func<JsonElement, T> selector)
    {
        if (!element.TryGetProperty(propertyName, out var property))
            throw new JsonException($"Required property '{propertyName}' not found.");

        if (property.ValueKind == JsonValueKind.Null)
            throw new JsonException($"Required property '{propertyName}' is null.");

        return selector(property);
    }

    /// <summary>
    /// Tries to get a property value as T.
    /// </summary>
    public static bool TryGetProperty<T>(this JsonElement element, string propertyName, out T? value, JsonSerializerOptions? options = null)
    {
        if (!element.TryGetProperty(propertyName, out var property) || property.ValueKind == JsonValueKind.Null)
        {
            value = default;
            return false;
        }

        try
        {
            value = property.Deserialize<T>(options ?? JsonParser.DefaultOptions);
            return true;
        }
        catch (JsonException)
        {
            value = default;
            return false;
        }
    }
}