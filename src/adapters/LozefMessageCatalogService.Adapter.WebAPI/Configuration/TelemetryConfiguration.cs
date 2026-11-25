using LozefMessageCatalogService.Adapter.WebAPI.Infrastructure.Telemetry;
using LozefMessageCatalogService.Core.Application.Telemetry;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using ActivitySources = LozefMessageCatalogService.Core.Application.Telemetry.ActivitySources;
using Meters = LozefMessageCatalogService.Core.Application.Telemetry.Meters;

namespace LozefMessageCatalogService.Adapter.WebAPI.Configuration;

/// <summary>
/// OpenTelemetry configuration for traces and metrics.
/// Traces export via OTLP to a collector (Jaeger in dev); metrics reuse the Prometheus endpoint.
/// </summary>
public static class TelemetryConfiguration
{
    public static IServiceCollection AddCatalogTelemetry(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var otlpEndpoint = configuration.GetValue<string>("OTel:Endpoint") ?? "http://localhost:4317";
        var serviceName = configuration.GetValue<string>("OTel:ServiceName") ?? "LozefMessageCatalogService";
        var serviceVersion = configuration.GetValue<string>("OTel:ServiceVersion") ?? "1.0.0";
        var environment = configuration.GetValue<string>("OTel:Environment") ?? "Development";
        var samplingRatio = configuration.GetValue<double?>("OTel:SamplingRatio") ?? 1.0;

        services.AddOpenTelemetry()
            .ConfigureResource(resource => resource
                .AddService(
                    serviceName: serviceName,
                    serviceVersion: serviceVersion)
                .AddAttributes(new Dictionary<string, object>
                {
                    ["deployment.environment"] = environment,
                    ["service.namespace"] = "lozef.catalog"
                }))
            .WithTracing(tracing =>
            {
                tracing
                    .SetSampler(new TraceIdRatioBasedSampler(samplingRatio))
                    .AddSource(ActivitySources.Name)
                    .AddSource("LozefMessageCatalogService.DlqReprocess")
                    .AddSource(Core.Application.Telemetry.ActivitySources.Name)
                    .AddAspNetCoreInstrumentation(options =>
                    {
                        options.RecordException = true;
                        options.Filter = context =>
                        {
                            // Exclude health checks and metrics from tracing
                            var path = context.Request.Path.Value ?? string.Empty;
                            return !path.StartsWith("/health", StringComparison.OrdinalIgnoreCase)
                                && !path.StartsWith("/metrics", StringComparison.OrdinalIgnoreCase);
                        };
                    })
                    .AddHttpClientInstrumentation(options =>
                    {
                        options.RecordException = true;
                    })
                    .AddOtlpExporter(options =>
                    {
                        options.Endpoint = new Uri(otlpEndpoint);
                        options.Protocol = OtlpExportProtocol.Grpc;
                        options.BatchExportProcessorOptions = new BatchExportProcessorOptions<System.Diagnostics.Activity>
                        {
                            MaxQueueSize = 2000,
                            MaxExportBatchSize = 500,
                            ScheduledDelayMilliseconds = 2000,
                            ExporterTimeoutMilliseconds = 30000
                        };
                    });
            })
            .WithMetrics(metrics =>
            {
                metrics
                    .AddMeter(Meters.Name)
                    .AddMeter("LozefMessageCatalogService.DlqReprocess")
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddRuntimeInstrumentation()
                    .AddPrometheusExporter();
            });

        return services;
    }
}