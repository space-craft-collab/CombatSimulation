using Testcontainers.Azurite;
using Xunit;

namespace OrleansMonsterArena.Tests;

/// <summary>
/// One Azurite container per test class: the Table Storage that
/// grain state and reminders persist to.
/// </summary>
public sealed class AzuriteFixture : IAsyncLifetime
{
    private readonly AzuriteContainer _container = new AzuriteBuilder(ComposeImages.Azurite).Build();

    /// <summary>
    /// The connection string of the running container.
    /// </summary>
    public string ConnectionString => _container.GetConnectionString();

    /// <summary>
    /// Starts the container.
    /// </summary>
    /// <returns>A task that completes once Azurite accepts requests.</returns>
    public async ValueTask InitializeAsync() => await _container.StartAsync();

    /// <summary>
    /// Freezes the container, as an outage of Table Storage: requests
    /// get no answer until <see cref="ResumeAsync"/>.
    /// </summary>
    /// <returns>A task that completes once Azurite stands still.</returns>
    public Task PauseAsync() => _container.PauseAsync(TestContext.Current.CancellationToken);

    /// <summary>
    /// Ends the outage. A test does so before its host shuts down: the
    /// silo signs off in Table Storage and would wait two minutes for
    /// an answer.
    /// </summary>
    /// <returns>A task that completes once Azurite runs again.</returns>
    public Task ResumeAsync() => _container.UnpauseAsync(CancellationToken.None);

    /// <summary>
    /// Stops and removes the container.
    /// </summary>
    /// <returns>A task that completes once the container is gone.</returns>
    public async ValueTask DisposeAsync() => await _container.DisposeAsync();
}
