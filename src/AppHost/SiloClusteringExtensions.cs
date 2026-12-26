using System.Net;
using Azure.Data.Tables;
using Orleans.Configuration;

/// <summary>
/// Chooses from configuration how the silo finds its cluster
/// (Phase 5).
/// </summary>
public static class SiloClusteringExtensions
{
    // Part of every stored grain state and reminder key: a changed
    // service id loses sight of all of them.
    private const string ServiceId = "orleans-monster-arena";

    private const string ClusterId = "arena";

    /// <summary>
    /// Registers the cluster membership: Azure Table Storage when the
    /// <see cref="SiloStorageExtensions.TableStorageConnectionName"/>
    /// connection string is set, so that every host on the same
    /// account joins one cluster, and a single silo on localhost
    /// otherwise — the same switch as grain state and reminders.
    /// </summary>
    /// <remarks>
    /// Several hosts on one machine need a port each
    /// (<c>Orleans:Endpoints:SiloPort</c>, 11111 by default).
    /// </remarks>
    /// <param name="silo">The silo being configured.</param>
    /// <param name="configuration">The host configuration.</param>
    /// <param name="environment">The host environment; in Development
    /// the silo listens on the loopback address only.</param>
    /// <returns>The same silo builder, for chaining.</returns>
    public static ISiloBuilder AddArenaClustering(
        this ISiloBuilder silo, IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(silo);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        var connectionString = configuration.GetConnectionString(SiloStorageExtensions.TableStorageConnectionName);

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return silo.UseLocalhostClustering();
        }

        return silo
            .Configure<ClusterOptions>(options =>
            {
                options.ServiceId = ServiceId;
                options.ClusterId = ClusterId;
            })
            .Configure<EndpointOptions>(options =>
            {
                // The gateway is for clients outside the cluster, and
                // there are none: the web host shares the silo's
                // process (ADR-0002).
                options.GatewayPort = 0;

                // Left unset, Orleans takes the machine's own network
                // address: right for a container, but it would open a
                // developer's silo to the local network.
                if (environment.IsDevelopment())
                {
                    options.AdvertisedIPAddress = IPAddress.Loopback;
                }
            })
            .UseAzureStorageClustering(options => options.TableServiceClient = new TableServiceClient(connectionString));
    }
}
