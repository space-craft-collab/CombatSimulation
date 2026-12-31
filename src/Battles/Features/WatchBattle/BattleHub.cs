using Battles.Features.GetBattle;
using Battles.Grains.Abstractions;
using Microsoft.AspNetCore.SignalR;

namespace Battles.Features.WatchBattle;

/// <summary>
/// SignalR hub at <c>/hubs/battles</c>: a client watches a battle and
/// receives a <see cref="BattleEventDto"/> on
/// <see cref="RoundResolvedMethod"/> after every round. The host of an
/// open battle also learns on <see cref="BattleStartedMethod"/> when an
/// opponent joined. Each silo's <see cref="BattleRelay"/> carries the
/// updates from the battle grain to this hub's local connections
/// (ADR-0014).
/// </summary>
/// <param name="relay">Manages grain-observer subscriptions for this process.</param>
internal sealed class BattleHub(BattleRelay relay) : Hub
{
    /// <summary>
    /// The route the hub is mapped to.
    /// </summary>
    public const string Route = "/hubs/battles";

    /// <summary>
    /// The client method that receives the round deltas.
    /// </summary>
    public const string RoundResolvedMethod = "RoundResolved";

    /// <summary>
    /// The client method that receives the battle's first state once
    /// an opponent joined an open battle.
    /// </summary>
    public const string BattleStartedMethod = "BattleStarted";

    /// <summary>
    /// The SignalR group of a battle's watchers.
    /// </summary>
    public static string GroupName(Guid battleId) => $"battle-{battleId}";

    /// <summary>
    /// Starts sending the battle's round deltas to the caller. The
    /// caller joins the group before subscribing to the grain, so no
    /// round falls between the snapshot and the first delta; a delta
    /// whose round the snapshot already shows can be ignored.
    /// </summary>
    /// <param name="battleId">The battle to watch.</param>
    /// <returns>The battle's state at the time of joining.</returns>
    /// <exception cref="HubException">The battle was never started.</exception>
    [HubMethodName("Watch")]
    public async Task<BattleResponse> WatchAsync(Guid battleId)
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, GroupName(battleId), Context.ConnectionAborted);

        BattleResponse? battle;
        try
        {
            battle = await relay.WatchAsync(battleId, Context.ConnectionId, Context.ConnectionAborted);
        }
        catch
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, GroupName(battleId), CancellationToken.None);
            throw;
        }

        if (battle is not null)
        {
            if (battle.Status == BattleStatus.Completed)
            {
                await Groups.RemoveFromGroupAsync(Context.ConnectionId, GroupName(battleId), CancellationToken.None);
            }

            return battle;
        }

        await Groups.RemoveFromGroupAsync(Context.ConnectionId, GroupName(battleId), CancellationToken.None);
        throw new HubException($"Battle {battleId} not found.");
    }

    /// <summary>
    /// Stops sending the battle's round deltas to the caller.
    /// </summary>
    /// <param name="battleId">The battle to stop watching.</param>
    /// <returns>A task that completes once the caller left the group.</returns>
    [HubMethodName("Unwatch")]
    public async Task UnwatchAsync(Guid battleId)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, GroupName(battleId), Context.ConnectionAborted);
        await relay.UnwatchAsync(battleId, Context.ConnectionId);
    }

    /// <summary>
    /// Releases the disconnected client's watches so the relay can
    /// unsubscribe from battles with no local watchers left.
    /// </summary>
    /// <param name="exception">The disconnect cause, if any.</param>
    /// <returns>A task that completes once cleanup is done.</returns>
    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        await relay.OnDisconnectedAsync(Context.ConnectionId);
        await base.OnDisconnectedAsync(exception);
    }
}
