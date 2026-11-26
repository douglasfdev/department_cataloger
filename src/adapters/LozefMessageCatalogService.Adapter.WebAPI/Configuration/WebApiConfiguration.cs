using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Asp.Versioning;
using Asp.Versioning.Conventions;
using LozefMesageCatalogService.Adapter.Infrastructure;
using LozefMesageCatalogService.Adapter.Infrastructure.Messaging;
using LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL;
using LozefMessageCatalogService.Adapter.WebAPI.Controllers;
using LozefMessageCatalogService.Adapter.WebAPI.Endpoints;
using LozefMessageCatalogService.Adapter.WebAPI.Infrastructure;
using LozefMessageCatalogService.Adapter.Workers;
using LozefMessageCatalogService.Core.Utils.Configuration;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using MongoDB.Bson;
using MongoDB.Driver;
using OpenTelemetry.Exporter.Prometheus;
using Scalar.AspNetCore;

namespace LozefMessageCatalogService.Adapter.WebAPI.Configuration;

/// <summary>
/// Centralized WebAPI configuration registration.
/// Keeps Program.cs clean by encapsulating all service registrations and middleware setup.
/// </summary>
public static class WebApiConfiguration
{
    /// <summary>
    /// Registers all WebAPI services: JSON, ProblemDetails, HealthChecks, Authentication, Infrastructure, Workers, Controllers, API Versioning, OpenAPI.
    /// </summary>
    /// <param name="services">Service collection.</param>
    /// <param name="configuration">Application configuration.</param>
    /// <param name="environment">Host environment.</param>
    /// <returns>The service collection for chaining.</returns>
    public static IServiceCollection AddWebApiServices(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        // Initialize static configuration accessor for cross-cutting utilities
        AppConfig.Initialize(configuration);

        // JSON serialization: camelCase, reject unknown members, enums as strings
        services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
            options.SerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        });

        // ProblemDetails for RFC 7807 error responses
        services.AddProblemDetails();
        services.AddExceptionHandler<ProblemDetailsExceptionHandler>();

        // API Versioning
        services.AddApiVersioning(options =>
        {
            options.DefaultApiVersion = new ApiVersion(1, 0);
            options.AssumeDefaultVersionWhenUnspecified = true;
            options.ReportApiVersions = true;
            options.ApiVersionReader = new UrlSegmentApiVersionReader();
        })
        .AddMvc(options =>
        {
            options.Conventions.Add(new VersionByNamespaceConvention());
        })
        .AddApiExplorer(options =>
        {
            options.GroupNameFormat = "'v'VVV";
            options.SubstituteApiVersionInUrl = true;
        });

        // Controllers with JSON options
        services.AddControllers(options =>
        {
            options.ReturnHttpNotAcceptable = true;
        })
        .AddJsonOptions(options =>
        {
            options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
            options.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
            options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        });

        // Built-in OpenAPI (Microsoft.AspNetCore.OpenApi) - no Swashbuckle needed
        services.AddOpenApi();

        // HttpContext accessor for identity/context propagation
        services.AddHttpContextAccessor();

        // Infrastructure: PostgreSQL, MongoDB, AI, Messaging, Workers
        services.AddCatalogInfrastructure(configuration);

        // Authentication & Authorization (JWT + Dev scheme)
        services.AddCatalogAuthentication(configuration, environment);

        // Health Checks: readiness (liveness is a simple endpoint)
        services.AddHealthChecks()
            .AddCheck<ReadinessHealthCheck>("ready", tags: new[] { "ready" });

        // Background workers (optional, controlled by App:RunWorkers)
        if (configuration.GetValue("App:RunWorkers", true))
        {
            services.AddCatalogWorkers();
        }

        // OpenTelemetry + Prometheus metrics + OTLP traces
        services.AddCatalogTelemetry(configuration);

        return services;
    }

    /// <summary>
    /// Configures the HTTP request pipeline: exception handling, auth, endpoints, health checks, OpenAPI.
    /// </summary>
    /// <param name="app">WebApplication instance.</param>
    /// <returns>The WebApplication for chaining.</returns>
    public static WebApplication UseWebApiPipeline(this WebApplication app)
    {
        // Global exception handler (ProblemDetails)
        app.UseExceptionHandler();

        // OpenAPI + Scalar UI (interactive API docs)
        if (app.Environment.IsDevelopment())
        {
            app.MapOpenApi(); // Maps to /openapi/v1.json
            app.MapScalarApiReference(options =>
            {
                options.Title = "Lozef Message Catalog API";
                options.Theme = ScalarTheme.Moon;
                options.DefaultHttpClient = new(ScalarTarget.CSharp, ScalarClient.HttpClient);
            }); // Maps to /scalar/v1
        }
        else
        {
            app.UseHttpsRedirection();
        }

        // Prometheus metrics endpoint
        app.MapPrometheusScrapingEndpoint();

        // Static simulator assets (same-origin, no bundler)
        app.UseDefaultFiles();
        app.UseStaticFiles(new StaticFileOptions
        {
            OnPrepareResponse = ctx =>
            {
                ctx.Context.Response.Headers.CacheControl = "no-store";
            }
        });

        // Authentication & Authorization
        app.UseAuthentication();
        app.UseAuthorization();

        // Controller routes
        app.MapControllers();

        // Catalog endpoints (public snapshot for dashboard)
        app.MapCatalogEndpoints();

        // AI Classification metrics endpoints
        app.MapAiMetricsEndpoints();

        // Root convenience redirect to the simulator (demo only)
        app.MapGet("/", () => Results.Redirect("/simulator/")).AllowAnonymous().ExcludeFromDescription();

        // Health endpoints
        app.MapGet("/health/live", () => Results.Ok(new { status = "live" }))
            .AllowAnonymous()
            .WithTags("Operations")
            .ExcludeFromDescription();

        app.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            Predicate = r => r.Tags.Contains("ready"),
            ResponseWriter = async (context, report) =>
            {
                context.Response.ContentType = "application/json";
                var body = new
                {
                    status = report.Status.ToString().ToLowerInvariant(),
                    checks = report.Entries.Select(e => new
                    {
                        name = e.Key,
                        status = e.Value.Status.ToString().ToLowerInvariant(),
                        description = e.Value.Description
                    })
                };
                await context.Response.WriteAsJsonAsync(body);
            }
        }).AllowAnonymous().WithTags("Operations").ExcludeFromDescription();

        return app;
    }
}

/// <summary>
/// Convention to derive API version from controller namespace (e.g., Controllers.V1).
/// </summary>
internal sealed class VersionByNamespaceConvention : IControllerConvention
{
    public bool Apply(IControllerConventionBuilder builder, ControllerModel controller)
    {
        var namespaceParts = controller.ControllerType.Namespace?.Split('.') ?? [];
        var versionPart = namespaceParts.LastOrDefault(p => p.StartsWith("V", StringComparison.OrdinalIgnoreCase));
        if (versionPart != null && int.TryParse(versionPart.AsSpan(1), out var major))
        {
            controller.ApiExplorer.GroupName = $"v{major}";
        }
        return true;
    }
}

/// <summary>
/// Configuration + dependency readiness. The API role only needs PostgreSQL to accept durable
/// work; MongoDB/transport degradation is reported as degraded, never blocking acceptance.
/// </summary>
public sealed class ReadinessHealthCheck(
    IServiceProvider services,
    IConfiguration configuration) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var data = new Dictionary<string, object>();
        bool degraded = false;

        string role = configuration.GetValueOrDefault("App:Role", "Api");
        bool needsMongo = !string.Equals(role, "Api", StringComparison.OrdinalIgnoreCase);

        var pgConnString = configuration.GetConnectionString("PostgreSQL");
        if (string.IsNullOrWhiteSpace(pgConnString))
        {
            data["postgresql"] = "missing_connection_string";
            return HealthCheckResult.Unhealthy("PostgreSQL connection string is not configured.", data: data);
        }

        try
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
            bool canConnect = await db.Database.CanConnectAsync(cancellationToken);
            data["postgresql"] = canConnect ? "ok" : "unreachable";
            if (!canConnect)
                return HealthCheckResult.Unhealthy("PostgreSQL is unreachable.", data: data);
        }
        catch (Exception ex)
        {
            data["postgresql"] = "unreachable";
            data["postgresqlError"] = ex.GetType().Name;
            return HealthCheckResult.Unhealthy("PostgreSQL is unreachable.", data: data);
        }

        if (needsMongo)
        {
            try
            {
                var client = services.GetRequiredService<IMongoClient>();
                var databaseName = configuration.GetValueOrDefault("Mongo:Database", "catalog");
                var database = client.GetDatabase(databaseName);
                await database.RunCommandAsync<BsonDocument>(
                    new BsonDocument("ping", 1), cancellationToken: cancellationToken);
                data["mongodb"] = "ok";
            }
            catch (Exception ex)
            {
                data["mongodb"] = "degraded";
                data["mongodbError"] = ex.GetType().Name;
                degraded = true;
            }
        }
        else
        {
            data["mongodb"] = "not_required_for_api_role";
        }

        data["role"] = role;
        data["traceId"] = Activity.Current?.Id ?? string.Empty;

        return degraded
            ? HealthCheckResult.Degraded("Running with degraded event delivery.", data: data)
            : HealthCheckResult.Healthy("Ready.", data: data);
    }
}