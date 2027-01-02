using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Shared.Infrastructure.Telemetry;

/// <summary>
/// Registers OpenTelemetry tracing and metrics (ADR-0006, roadmap
/// Phase 1). OTLP export targets a future collector (Phase 7
/// Grafana stack) when configured; console export gives local
/// visibility in Development.
/// </summary>
public static class TelemetryExtensions
{
    private const string ServiceName = "OrleansMonsterArena";
    private const string OtlpEndpointKey = "OTEL_EXPORTER_OTLP_ENDPOINT";
    private const string OtlpTracesEndpointKey = "OTEL_EXPORTER_OTLP_TRACES_ENDPOINT";
    private const string OtlpMetricsEndpointKey = "OTEL_EXPORTER_OTLP_METRICS_ENDPOINT";

    /// <summary>
    /// Adds OpenTelemetry tracing and metrics with ASP.NET Core,
    /// HTTP-client and runtime instrumentation. OTLP export is added
    /// only when an OTLP endpoint is configured, avoiding background
    /// export failures when no collector is present. In the
    /// Development environment a console exporter is added as well,
    /// so telemetry is visible without a collector.
    /// </summary>
    /// <param name="services">The service collection to register into.</param>
    /// <param name="configuration">The host configuration; checked for OTLP endpoints.</param>
    /// <param name="environment">The host environment; decides whether the console exporter is added.</param>
    /// <returns>The same service collection for chaining.</returns>
    public static IServiceCollection AddArenaTelemetry(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        var useConsoleExporter = environment.IsDevelopment();
        var hasSharedOtlpEndpoint = !string.IsNullOrWhiteSpace(configuration[OtlpEndpointKey]);
        var exportTracesOtlp = hasSharedOtlpEndpoint
            || !string.IsNullOrWhiteSpace(configuration[OtlpTracesEndpointKey]);
        var exportMetricsOtlp = hasSharedOtlpEndpoint
            || !string.IsNullOrWhiteSpace(configuration[OtlpMetricsEndpointKey]);

        services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(ServiceName))
            .WithTracing(tracing =>
            {
                tracing
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation();

                if (exportTracesOtlp)
                {
                    tracing.AddOtlpExporter();
                }

                if (useConsoleExporter)
                {
                    tracing.AddConsoleExporter();
                }
            })
            .WithMetrics(metrics =>
            {
                metrics
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddRuntimeInstrumentation();

                if (exportMetricsOtlp)
                {
                    metrics.AddOtlpExporter();
                }

                if (useConsoleExporter)
                {
                    metrics.AddConsoleExporter();
                }
            });

        return services;
    }
}
