using Battles.Grains.Abstractions;

namespace Battles.Features.WatchBattle;

/// <summary>
/// Per-battle state tracked by <see cref="BattleRelay"/>: which local
/// SignalR connections are watching it, the furthest state already
/// delivered to them, and a FIFO queue that serializes grain
/// subscribe, unsubscribe and renewal calls for this battle.
/// </summary>
internal sealed class WatchedBattle
{
    private Task _tail = Task.CompletedTask;

    /// <summary>
    /// The local SignalR connections currently watching this battle.
    /// Guarded by the relay's lock.
    /// </summary>
    public HashSet<string> Connections { get; } = [];

    /// <summary>
    /// Whether the relay has recorded a baseline state for this battle.
    /// Guarded by the relay's lock.
    /// </summary>
    public bool HasState { get; private set; }

    /// <summary>
    /// The furthest lifecycle status delivered or observed so far.
    /// Guarded by the relay's lock.
    /// </summary>
    public BattleStatus LastStatus { get; private set; }

    /// <summary>
    /// The furthest round delivered or observed so far.
    /// Guarded by the relay's lock.
    /// </summary>
    public int LastRound { get; private set; }

    /// <summary>
    /// True once this entry has been removed from the relay's table.
    /// Guarded by the relay's lock.
    /// </summary>
    public bool Removed { get; set; }

    /// <summary>
    /// Advances the recorded progress when <paramref name="status"/>
    /// and <paramref name="round"/> are ahead of what was already seen.
    /// Caller must hold the relay's lock.
    /// </summary>
    /// <returns><see langword="true"/> if the progress moved forward.</returns>
    public bool TryAdvance(BattleStatus status, int round)
    {
        if (!HasState)
        {
            HasState = true;
            LastStatus = status;
            LastRound = round;
            return true;
        }

        if (!IsAhead(status, round))
        {
            return false;
        }

        LastStatus = status;
        LastRound = round;
        return true;
    }

    /// <summary>
    /// Returns whether <paramref name="status"/> and
    /// <paramref name="round"/> are strictly ahead of the recorded
    /// progress. Caller must hold the relay's lock.
    /// </summary>
    public bool IsAhead(BattleStatus status, int round) =>
        HasState && (status > LastStatus || (status == LastStatus && round > LastRound));

    /// <summary>
    /// Runs <paramref name="work"/> after every earlier queued
    /// subscription operation for this battle has finished.
    /// </summary>
    public async Task<T> RunSerializedAsync<T>(Lock gate, Func<Task<T>> work)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task previous;
        lock (gate)
        {
            previous = _tail;
            _tail = completion.Task;
        }

        try
        {
            await previous;
            return await work();
        }
        finally
        {
            completion.SetResult();
        }
    }

    /// <summary>
    /// Runs <paramref name="work"/> after every earlier queued
    /// subscription operation for this battle has finished.
    /// </summary>
    public async Task RunSerializedAsync(Lock gate, Func<Task> work) =>
        await RunSerializedAsync(gate, async () =>
        {
            await work();
            return true;
        });
}
