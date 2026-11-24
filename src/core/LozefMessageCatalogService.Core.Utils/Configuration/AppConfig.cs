using Microsoft.Extensions.Configuration;

namespace LozefMessageCatalogService.Core.Utils.Configuration;

/// <summary>
/// Static configuration accessor that caches parsed configuration values.
/// Use this for application-wide configuration access after initialization.
/// Thread-safe for concurrent reads after initialization.
/// </summary>
public static class AppConfig
{
    private static IConfiguration? _configuration;
    private static readonly object _lock = new();

    /// <summary>
    /// Initializes the static configuration accessor.
    /// Must be called once at application startup before any Get methods.
    /// </summary>
    /// <param name="configuration">The application's IConfiguration.</param>
    /// <exception cref="InvalidOperationException">Thrown if already initialized.</exception>
    public static void Initialize(IConfiguration configuration)
    {
        lock (_lock)
        {
            if (_configuration is not null)
                throw new InvalidOperationException("AppConfig is already initialized.");

            _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        }
    }

    /// <summary>
    /// Gets the underlying IConfiguration instance.
    /// </summary>
    /// <exception cref="InvalidOperationException">Thrown if not initialized.</exception>
    public static IConfiguration Configuration
    {
        get
        {
            if (_configuration is null)
                throw new InvalidOperationException("AppConfig not initialized. Call AppConfig.Initialize() at startup.");
            return _configuration;
        }
    }

    /// <summary>
    /// Tries to get a configuration section and bind it to type T.
    /// </summary>
    public static bool TryGetConfig<T>(string sectionPath, out T? value)
        where T : class, new()
        => Configuration.TryGetConfig(sectionPath, out value);

    /// <summary>
    /// Tries to get a configuration section and parse it using a custom selector.
    /// </summary>
    public static bool TryGetConfigWithSelector<T>(string sectionPath, Func<IConfigurationSection, T> selector, out T? value)
        => Configuration.TryGetConfigWithSelector(sectionPath, selector, out value);

    /// <summary>
    /// Gets a required configuration section bound to type T.
    /// </summary>
    public static T GetRequiredConfig<T>(string sectionPath)
        where T : class, new()
        => Configuration.GetRequiredConfig<T>(sectionPath);

    /// <summary>
    /// Gets a required configuration section parsed with a custom selector.
    /// </summary>
    public static T GetRequiredConfig<T>(string sectionPath, Func<IConfigurationSection, T> selector)
        => Configuration.GetRequiredConfig(sectionPath, selector);

    /// <summary>
    /// Gets a configuration value with default fallback.
    /// </summary>
    public static T GetValueOrDefault<T>(string key, T defaultValue = default!)
        => Configuration.GetValueOrDefault(key, defaultValue);

    /// <summary>
    /// Gets a configuration value with custom parser and default fallback.
    /// </summary>
    public static T GetValueOrDefault<T>(string key, Func<string, T> parser, T defaultValue = default!)
        => Configuration.GetValueOrDefault(key, parser, defaultValue);

    /// <summary>
    /// Checks if a configuration section exists.
    /// </summary>
    public static bool HasSection(string sectionPath)
        => Configuration.HasSection(sectionPath);

    /// <summary>
    /// Resets the configuration (mainly for testing).
    /// </summary>
    public static void Reset()
    {
        lock (_lock)
        {
            _configuration = null;
        }
    }
}