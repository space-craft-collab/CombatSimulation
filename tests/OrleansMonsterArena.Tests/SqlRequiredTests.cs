using Microsoft.AspNetCore.Hosting;
using Shared.Infrastructure.Persistence;
using Xunit;

namespace OrleansMonsterArena.Tests;

/// <summary>
/// Proves ADR-0011: the host refuses to start without the
/// <c>Sql</c> connection string, in Production as well as in
/// Development.
/// </summary>
[Collection(IntegrationCollectionDefinition.Name)]
public sealed class SqlRequiredTests
{
    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task BootHost_WithoutSqlConnectionString_ThrowsInvalidOperationException(string environment)
    {
        // Arrange
        await using var host = AppHostFixture.CreateFactory(string.Empty, string.Empty, TimeSpan.FromSeconds(15));
        var configured = host.WithWebHostBuilder(builder => builder.UseEnvironment(environment));

        // Act
        var exception = Assert.Throws<InvalidOperationException>(() =>
        {
            using var _ = configured.CreateClient();
        });

        // Assert
        Assert.Contains(ModuleDatabaseExtensions.ConnectionName, exception.Message, StringComparison.Ordinal);
    }
}
