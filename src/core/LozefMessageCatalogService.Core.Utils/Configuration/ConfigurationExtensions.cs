using Microsoft.Extensions.Configuration;

namespace LozefMessageCatalogService.Core.Utils.Configuration;

/// <summary>
/// Extension methods for IConfiguration providing type-safe configuration retrieval
/// with optional custom parsing via selector functions.
/// </summary>
public static class ConfigurationExtensions
{
    /// <summary>
    /// Tries to get a configuration section and bind it to type T.
    /// Returns true if the section exists and binding succeeds.
    /// </summary>
    /// <typeparam name="T">Target type (must have parameterless constructor).</typeparam>
    /// <param name="configuration">Configuration root.</param>
    /// <param name="sectionPath">Configuration section path (e.g., "AI", "Database:ConnectionString").</param>
    /// <param name="value">Bound configuration object if successful.</param>
    /// <returns>True if section exists and binding succeeded.</returns>
    public static bool TryGetConfig<T>(this IConfiguration configuration, string sectionPath, out T? value)
        where T : class, new()
    {
        var section = configuration.GetSection(sectionPath);
        if (!section.Exists())
        {
            value = null;
            return false;
        }

        try
        {
            value = section.Get<T>();
            return value is not null;
        }
        catch
        {
            value = null;
            return false;
        }
    }

    /// <summary>
    /// Tries to get a configuration section and bind it to type T using a custom selector.
    /// The selector receives the IConfigurationSection and returns the parsed value.
    /// Useful for complex types, validation, or when you need to combine multiple values.
    /// </summary>
    /// <typeparam name="T">Target type.</typeparam>
    /// <param name="configuration">Configuration root.</param>
    /// <param name="sectionPath">Configuration section path.</param>
    /// <param name="selector">Function that parses the section into T.</param>
    /// <param name="value">Parsed value if successful.</param>
    /// <returns>True if section exists and selector succeeded.</returns>
    public static bool TryGetConfigWithSelector<T>(this IConfiguration configuration, string sectionPath, Func<IConfigurationSection, T> selector, out T? value)
    {
        var section = configuration.GetSection(sectionPath);
        if (!section.Exists())
        {
            value = default;
            return false;
        }

        try
        {
            value = selector(section);
            return value is not null;
        }
        catch
        {
            value = default;
            return false;
        }
    }

    /// <summary>
    /// Gets a configuration section and binds it to type T.
    /// Throws if section doesn't exist or binding fails.
    /// </summary>
    /// <typeparam name="T">Target type (must have parameterless constructor).</typeparam>
    /// <param name="configuration">Configuration root.</param>
    /// <param name="sectionPath">Configuration section path.</param>
    /// <returns>Bound configuration object.</returns>
    /// <exception cref="InvalidOperationException">Thrown when section doesn't exist or binding fails.</exception>
    public static T GetRequiredConfig<T>(this IConfiguration configuration, string sectionPath)
        where T : class, new()
    {
        if (!TryGetConfig<T>(configuration, sectionPath, out var value))
            throw new InvalidOperationException($"Required configuration section '{sectionPath}' not found or invalid.");
        return value!;
    }

    /// <summary>
    /// Gets a configuration section and parses it using a custom selector.
    /// Throws if section doesn't exist or selector fails.
    /// </summary>
    /// <typeparam name="T">Target type.</typeparam>
    /// <param name="configuration">Configuration root.</param>
    /// <param name="sectionPath">Configuration section path.</param>
    /// <param name="selector">Function that parses the section into T.</param>
    /// <returns>Parsed value.</returns>
    /// <exception cref="InvalidOperationException">Thrown when section doesn't exist or selector fails.</exception>
    public static T GetRequiredConfig<T>(this IConfiguration configuration, string sectionPath, Func<IConfigurationSection, T> selector)
    {
        if (!TryGetConfigWithSelector(configuration, sectionPath, selector, out var value))
            throw new InvalidOperationException($"Required configuration section '{sectionPath}' not found or invalid.");
        return value!;
    }

    /// <summary>
    /// Gets a configuration value as T with a default fallback.
    /// </summary>
    /// <typeparam name="T">Target type.</typeparam>
    /// <param name="configuration">Configuration root.</param>
    /// <param name="key">Configuration key.</param>
    /// <param name="defaultValue">Default value if key doesn't exist or parsing fails.</param>
    /// <returns>Configuration value or default.</returns>
    public static T GetValueOrDefault<T>(this IConfiguration configuration, string key, T defaultValue = default!)
    {
        var value = configuration[key];
        if (string.IsNullOrEmpty(value))
            return defaultValue;

        try
        {
            return (T)Convert.ChangeType(value, typeof(T));
        }
        catch
        {
            return defaultValue;
        }
    }

    /// <summary>
    /// Gets a configuration value as T using a custom parser with default fallback.
    /// </summary>
    /// <typeparam name="T">Target type.</typeparam>
    /// <param name="configuration">Configuration root.</param>
    /// <param name="key">Configuration key.</param>
    /// <param name="parser">Custom parser function (string -> T).</param>
    /// <param name="defaultValue">Default value if key doesn't exist or parsing fails.</param>
    /// <returns>Parsed value or default.</returns>
    public static T GetValueOrDefault<T>(this IConfiguration configuration, string key, Func<string, T> parser, T defaultValue = default!)
    {
        var value = configuration[key];
        if (string.IsNullOrEmpty(value))
            return defaultValue;

        try
        {
            return parser(value);
        }
        catch
        {
            return defaultValue;
        }
    }

    /// <summary>
    /// Checks if a configuration section exists and has any children or value.
    /// </summary>
    /// <param name="configuration">Configuration root.</param>
    /// <param name="sectionPath">Configuration section path.</param>
    /// <returns>True if section exists.</returns>
    public static bool HasSection(this IConfiguration configuration, string sectionPath)
        => configuration.GetSection(sectionPath).Exists();
}

/// <summary>
/// Strongly-typed configuration binder for common patterns.
/// </summary>
public static class ConfigurationBinder
{
    /// <summary>
    /// Binds a configuration section to a record/struct with required properties.
    /// Throws if any required property is missing.
    /// </summary>
    /// <typeparam name="T">Target record/struct type.</typeparam>
    /// <param name="section">Configuration section.</param>
    /// <returns>Bound instance.</returns>
    public static T BindRequired<T>(this IConfigurationSection section)
    {
        var instance = section.Get<T>();
        if (instance is null)
            throw new InvalidOperationException($"Failed to bind configuration section '{section.Path}' to type {typeof(T).Name}.");

        // Validate required properties on records/structs
        var requiredProps = typeof(T).GetProperties()
            .Where(p => Attribute.IsDefined(p, typeof(System.ComponentModel.DataAnnotations.RequiredAttribute)));

        foreach (var prop in requiredProps)
        {
            var value = prop.GetValue(instance);
            if (value is null || (value is string s && string.IsNullOrWhiteSpace(s)))
                throw new InvalidOperationException($"Required configuration property '{prop.Name}' in section '{section.Path}' is missing or empty.");
        }

        return instance;
    }

    /// <summary>
    /// Binds a configuration section to a record/struct with optional properties.
    /// Returns null if section doesn't exist.
    /// </summary>
    /// <typeparam name="T">Target record/struct type.</typeparam>
    /// <param name="section">Configuration section.</param>
    /// <returns>Bound instance or null.</returns>
    public static T? BindOptional<T>(this IConfigurationSection section)
    {
        if (!section.Exists())
            return default;

        return section.Get<T>();
    }
}