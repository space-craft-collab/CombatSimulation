using Microsoft.EntityFrameworkCore;
using Players.Infrastructure;
using Xunit;

namespace OrleansMonsterArena.Tests;

/// <summary>
/// Covers input guards on <see cref="PlayerStatsReadRepository"/>
/// without a database.
/// </summary>
public sealed class PlayerStatsReadRepositoryTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("alice ")]
    [InlineData(" alice")]
    [InlineData("this-player-id-has-sixty-five-characters-one-more-than-allowed-64")]
    public async Task FindAsync_InvalidPlayerId_ReturnsNullWithoutQueryingDatabase(string playerId)
    {
        // Arrange
        var repository = new PlayerStatsReadRepository(new ThrowingDbContextFactory());

        // Act
        var result = await repository.FindAsync(playerId, Cancellation);

        // Assert
        Assert.Null(result);
    }

    [Fact]
    public async Task FindAsync_NullPlayerId_ThrowsArgumentNullException()
    {
        // Arrange
        var repository = new PlayerStatsReadRepository(new ThrowingDbContextFactory());

        // Act
        var find = () => repository.FindAsync(null!, Cancellation);

        // Assert
        await Assert.ThrowsAsync<ArgumentNullException>(find);
    }

    private sealed class ThrowingDbContextFactory : IDbContextFactory<PlayersDbContext>
    {
        public PlayersDbContext CreateDbContext() =>
            throw new InvalidOperationException("Invalid player ids must not query SQL Server.");
    }
}
