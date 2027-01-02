using Microsoft.EntityFrameworkCore;
using Players.Contracts;
using Players.Domain;

namespace Players.Infrastructure;

/// <summary>
/// Read side of the player stats table. Every call uses its own
/// short-lived, non-tracking context.
/// </summary>
/// <param name="contexts">Creates the Players contexts.</param>
internal sealed class PlayerStatsReadRepository(IDbContextFactory<PlayersDbContext> contexts)
{
    /// <summary>
    /// Looks up a player's stats.
    /// </summary>
    /// <param name="playerId">The player id.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The stats, or <see langword="null"/> if the player
    /// has no decided battle yet.</returns>
    public async Task<PlayerStats?> FindAsync(string playerId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(playerId);

        // Blank, overlong, or outer-whitespace ids can never exist in
        // the store; reject them before hitting SQL Server so long
        // inputs cannot bind as nvarchar(max) and force a table scan.
        if (string.IsNullOrWhiteSpace(playerId)
            || playerId.Length > PlayerIds.MaxLength
            || PlayerIds.HasOuterWhitespace(playerId))
        {
            return null;
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);

        var stats = await context.Stats
            .AsNoTracking()
            .SingleOrDefaultAsync(stats => stats.PlayerId == playerId, cancellationToken);

        // SQL Server ignores trailing spaces when it compares, so
        // "alice " would find "alice" too; an id matches only exactly.
        return stats?.PlayerId == playerId ? stats : null;
    }
}
