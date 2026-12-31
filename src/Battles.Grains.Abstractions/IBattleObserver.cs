using Orleans.Concurrency;

namespace Battles.Grains.Abstractions;

/// <summary>
/// Grain observer that receives a battle's live updates for one
/// silo's SignalR watchers (ADR-0014). Methods are one-way so a dead
/// observer silo never stalls a battle turn or its hand-over.
/// </summary>
public interface IBattleObserver : IGrainObserver
{
    /// <summary>
    /// Receives the delta of a round that just resolved and was stored.
    /// </summary>
    /// <param name="delta">What happened in the round and where the battle stands afterwards.</param>
    /// <returns>A task that completes once the notification has been dispatched.</returns>
    [OneWay]
    Task OnRoundResolvedAsync(BattleRoundDelta delta);

    /// <summary>
    /// Receives the first state of an open battle once an opponent joined.
    /// </summary>
    /// <param name="battle">The battle's state as round 1 begins.</param>
    /// <returns>A task that completes once the notification has been dispatched.</returns>
    [OneWay]
    Task OnBattleStartedAsync(BattleState battle);
}
