using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using OpenTelemetry.Exporter;
using Shared.Infrastructure.Telemetry;
using Xunit;

namespace OrleansMonsterArena.Tests;

/// <summary>
/// Covers OpenTelemetry exporter registration in
/// <see cref="TelemetryExtensions"/> without booting the host.
/// </summary>
public sealed class TelemetryExtensionsTests
{
    [Fact]
    public void AddArenaTelemetry_WithoutOtlpEndpoint_DoesNotRegisterOtlpExporter()
    {
        // Arrange
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().Build();
        var environment = new TestHostEnvironment(Environments.Production);

        // Act
        services.AddArenaTelemetry(configuration, environment);

        // Assert
        Assert.DoesNotContain(services, IsOtlpExporterService);
    }

    [Theory]
    [InlineData("OTEL_EXPORTER_OTLP_ENDPOINT")]
    [InlineData("OTEL_EXPORTER_OTLP_TRACES_ENDPOINT")]
    [InlineData("OTEL_EXPORTER_OTLP_METRICS_ENDPOINT")]
    public void AddArenaTelemetry_WithOtlpEndpoint_RegistersOtlpExporter(string setting)
    {
        // Arrange
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [setting] = "http://collector:4317",
            })
            .Build();
        var environment = new TestHostEnvironment(Environments.Production);

        // Act
        services.AddArenaTelemetry(configuration, environment);

        // Assert
        Assert.Contains(services, IsOtlpExporterService);
    }

    private static bool IsOtlpExporterService(ServiceDescriptor descriptor) =>
        descriptor.ServiceType == typeof(OtlpExporterOptions)
        || descriptor.ServiceType.GenericTypeArguments.Contains(typeof(OtlpExporterOptions));

    private sealed class TestHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;

        public string ApplicationName { get; set; } = nameof(TelemetryExtensionsTests);

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
