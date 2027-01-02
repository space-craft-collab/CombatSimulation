using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Orleans.Storage;

namespace OrleansMonsterArena.Tests;

/// <summary>
/// A host of its own whose grain storage fails on request
/// (<see cref="FailingGrainStorage"/>).
/// </summary>
/// <param name="sql">The SQL Server the cold path runs on.</param>
public sealed class FailingStorageHostFixture(SqlServerFixture sql) : IAsyncDisposable
{
    // The name AddArenaStorage registers the grain storage under.
    private const string StorageName = "Default";

    private readonly WebApplicationFactory<Program> _host = AppHostFixture.CreateFactory(
        sql.ConnectionStringFor("StorageFailureTests"), string.Empty, TimeSpan.FromMinutes(5));

    private WebApplicationFactory<Program>? _failing;

    /// <summary>
    /// The host's services; the host boots on first use.
    /// </summary>
    public IServiceProvider Services => (_failing ??= _host.WithWebHostBuilder(builder =>
        builder.ConfigureTestServices(ConfigureServices))).Services;

    /// <summary>
    /// The storage every grain of the host persists to.
    /// </summary>
    internal FailingGrainStorage Storage =>
        (FailingGrainStorage)Services.GetRequiredKeyedService<IGrainStorage>(StorageName);

    /// <summary>
    /// The controllable clock the battle grains read from.
    /// </summary>
    internal ShiftableTimeProvider Clock =>
        (ShiftableTimeProvider)Services.GetRequiredService<TimeProvider>();

    /// <summary>
    /// Shuts the host back down.
    /// </summary>
    /// <returns>A task that completes once the host has stopped.</returns>
    public async ValueTask DisposeAsync()
    {
        if (_failing is not null)
        {
            await _failing.DisposeAsync();
        }

        await _host.DisposeAsync();
    }

    private static void ConfigureServices(IServiceCollection services)
    {
        services.Replace(ServiceDescriptor.Singleton<TimeProvider, ShiftableTimeProvider>());

        var registered = services.Single(service =>
            service.ServiceType == typeof(IGrainStorage) && Equals(service.ServiceKey, StorageName));
        var create = registered.KeyedImplementationFactory
            ?? throw new InvalidOperationException("The grain storage is not registered through a factory.");

        services.Remove(registered);
        services.AddKeyedSingleton<IGrainStorage>(StorageName, (provider, key) =>
            new FailingGrainStorage((IGrainStorage)create(provider, key)));
    }
}
