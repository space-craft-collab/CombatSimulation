using Microsoft.AspNetCore.Hosting;
using Xunit;

namespace OrleansMonsterArena.Tests;

/// <summary>
/// Outside Development the silo must not silently fall back to
/// localhost clustering and in-memory storage: a missing
/// <c>TableStorage</c> connection string fails at startup instead of
/// booting isolated split-brain replicas.
/// </summary>
[Collection(IntegrationCollectionDefinition.Name)]
public sealed class TableStorageRequiredTests
{
    private const string DummySql =
        "Server=127.0.0.1,1;Database=Unused;Integrated Security=false;User Id=nobody;Password=none;Connect Timeout=1";

    [Fact]
    public async Task BootHost_ProductionWithoutTableStorage_ThrowsInvalidOperationException()
    {
        // Arrange
        await using var host = AppHostFixture.CreateFactory(DummySql, string.Empty, TimeSpan.FromSeconds(15));
        var production = host.WithWebHostBuilder(builder => builder.UseEnvironment("Production"));

        // Act
        var exception = Assert.Throws<InvalidOperationException>(() =>
        {
            using var _ = production.CreateClient();
        });

        // Assert
        Assert.Contains(
            SiloStorageExtensions.TableStorageConnectionName,
            exception.Message,
            StringComparison.Ordinal);
    }
}
