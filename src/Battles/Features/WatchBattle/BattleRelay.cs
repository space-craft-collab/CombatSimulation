using System.Diagnostics.CodeAnalysis;
using Battles.Domain;
using Battles.Features.GetBattle;
using Battles.Grains.Abstractions;
using Battles.Infrastructure;
using Microsoft.Extensions.Logging;

namespace Battles.Features.WatchBattle;

/// <summary>
/// One relay per silo process (ADR-0014): subscribes to battle grains
/// as an <see cref="IBattleObserver"/> while at least one local SignalR
/// connection watches the battle, renews subscriptions on an interval
/// so they survive a battle silo's crash, closes gaps on renewal, and
/// reads completed battles whose grain already cleared from the cold
/// store.
/// </summary>
internal sealed class BattleRelay : IBattleObserver
{
    // Bounds how many grain renewals run side by side so stalled calls
    // to a dead silo cannot push healthy battles past ObserverExpiry
    // without flooding the cluster on a large silo.
    private const int MaxConcurrentRenewals = 8;

    private readonly Func<Guid, IBattleObserver, Task<BattleState>> _subscribe;
    private readonly Func<Guid, IBattleObserver, Task> _unsubscribe;
    private readonly Func<Guid, CancellationToken, Task<BattleSnapshot?>> _findSnapshot;
    private readonly Func<BattleEventDto, Task> _publishDelta;
    private readonly Func<BattleResponse, Task> _publishStarted;
    private readonly ILogger<BattleRelay> _logger;
    private readonly Lazy<IBattleObserver> _observer;

    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, WatchedBattle> _watched = [];
    private readonly Dictionary<string, HashSet<Guid>> _connections = [];

    /// <summary>
    /// Creates the silo's battle relay.
    /// </summary>
    /// <param name="grains">Reaches battle grains and creates the observer reference.</param>
    /// <param name="snapshots">Reads completed battles whose grain already handed over.</param>
    /// <param name="publisher">Pushes deltas to this process's SignalR groups.</param>
    /// <param name="logger">Logs transient renewal and unsubscribe failures.</param>
    public BattleRelay(
        IGrainFactory grains,
        BattleSnapshotReadRepository snapshots,
        BattleEventPublisher publisher,
        ILogger<BattleRelay> logger)
        : this(
            (battleId, observer) => grains.GetGrain<ILiveBattleGrain>(battleId).SubscribeAsync(observer),
            (battleId, observer) => grains.GetGrain<ILiveBattleGrain>(battleId).UnsubscribeAsync(observer),
            snapshots.FindAsync,
            publisher.PublishAsync,
            publisher.PublishStartedAsync,
            grains.CreateObjectReference<IBattleObserver>,
            logger)
    {
    }

    // Delegate seam for deterministic unit tests (ADR-0010).
    internal BattleRelay(
        Func<Guid, IBattleObserver, Task<BattleState>> subscribe,
        Func<Guid, IBattleObserver, Task> unsubscribe,
        Func<Guid, CancellationToken, Task<BattleSnapshot?>> findSnapshot,
        Func<BattleEventDto, Task> publishDelta,
        Func<BattleResponse, Task> publishStarted,
        Func<IBattleObserver, IBattleObserver> createObserver,
        ILogger<BattleRelay> logger)
    {
        _subscribe = subscribe;
        _unsubscribe = unsubscribe;
        _findSnapshot = findSnapshot;
        _publishDelta = publishDelta;
        _publishStarted = publishStarted;
        _logger = logger;
        _observer = new Lazy<IBattleObserver>(
            () => createObserver(this),
            LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>
    /// The Orleans observer reference representing this silo's relay.
    /// </summary>
    internal IBattleObserver Observer => _observer.Value;

    /// <summary>
    /// Starts watching <paramref name="battleId"/> for
    /// <paramref name="connectionId"/> and returns the battle's current
    /// state, or <see langword="null"/> if neither the grain nor the
    /// cold store knows it.
    /// </summary>
    public async Task<BattleResponse?> WatchAsync(
        Guid battleId,
        string connectionId,
        CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            WatchedBattle entry;
            lock (_gate)
            {
                if (!_watched.TryGetValue(battleId, out entry!))
                {
                    entry = new WatchedBattle();
                    _watched[battleId] = entry;
                }

                entry.Connections.Add(connectionId);
                if (!_connections.TryGetValue(connectionId, out var battles))
                {
                    battles = [];
                    _connections[connectionId] = battles;
                }

                battles.Add(battleId);
            }

            var (retry, response) = await entry.RunSerializedAsync(_gate, async () =>
            {
                lock (_gate)
                {
                    if (entry.Removed)
                    {
                        return (Retry: true, Response: (BattleResponse?)null);
                    }
                }

                bool shouldUnsubscribe = false;
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    shouldUnsubscribe = true;
                    var state = await _subscribe(battleId, _observer.Value);
                    shouldUnsubscribe = state.Status is BattleStatus.WaitingForPlayers or BattleStatus.InProgress;
                    var current = await HandleWatchSubscribeAsync(
                        battleId, entry, connectionId, state, cancellationToken);
                    return (Retry: false, Response: current);
                }
                catch
                {
                    await DetachAsync(battleId, entry, connectionId, unsubscribeIfEmpty: shouldUnsubscribe);
                    throw;
                }
            });

            if (!retry)
            {
                return response;
            }
        }
    }

    /// <summary>
    /// Stops watching <paramref name="battleId"/> for
    /// <paramref name="connectionId"/> and unsubscribes from the grain
    /// if no local connection watches it anymore.
    /// </summary>
    public async Task UnwatchAsync(Guid battleId, string connectionId)
    {
        WatchedBattle? entry;
        lock (_gate)
        {
            RemoveConnectionIndexUnderGate(connectionId, battleId);
            _watched.TryGetValue(battleId, out entry);
        }

        if (entry is null)
        {
            return;
        }

        await entry.RunSerializedAsync(
            _gate,
            () => DetachAsync(battleId, entry, connectionId, unsubscribeIfEmpty: true));
    }

    /// <summary>
    /// Cleans up every battle watched by a SignalR connection that
    /// disconnected.
    /// </summary>
    public async Task OnDisconnectedAsync(string connectionId)
    {
        List<Guid>? battleIds;
        lock (_gate)
        {
            if (!_connections.Remove(connectionId, out var watched) || watched.Count == 0)
            {
                return;
            }

            battleIds = [.. watched];
        }

        foreach (var battleId in battleIds)
        {
            await UnwatchAsync(battleId, connectionId);
        }
    }

    /// <summary>
    /// Renews every active grain-observer subscription on this silo,
    /// delivering any missed progress or cold-store completion to local
    /// watchers.
    /// </summary>
    public async Task RenewAllAsync(CancellationToken cancellationToken)
    {
        List<(Guid BattleId, WatchedBattle Entry)> snapshot;
        lock (_gate)
        {
            if (_watched.Count == 0)
            {
                return;
            }

            snapshot = [.. _watched.Select(pair => (pair.Key, pair.Value))];
        }

        var options = new ParallelOptions
        {
            MaxDegreeOfParallelism = MaxConcurrentRenewals,
            CancellationToken = cancellationToken,
        };

        await Parallel.ForEachAsync(
            snapshot,
            options,
            async (item, ct) => await RenewOneAsync(item.BattleId, item.Entry, ct));
    }

    /// <inheritdoc />
    public Task OnRoundResolvedAsync(BattleRoundDelta delta)
    {
        ArgumentNullException.ThrowIfNull(delta);

        lock (_gate)
        {
            if (!_watched.TryGetValue(delta.BattleId, out var entry) || entry.Connections.Count == 0)
            {
                return Task.CompletedTask;
            }

            // While running, the grain incremented its round to delta.Round + 1;
            // once completed, delta.Round is the final round itself.
            var progressRound = delta.Status == BattleStatus.Completed ? delta.Round : delta.Round + 1;
            entry.TryAdvance(delta.Status, progressRound);
        }

        return _publishDelta(BattleEventDto.From(delta));
    }

    /// <inheritdoc />
    public Task OnBattleStartedAsync(BattleState battle)
    {
        ArgumentNullException.ThrowIfNull(battle);

        lock (_gate)
        {
            if (!_watched.TryGetValue(battle.BattleId, out var entry) || entry.Connections.Count == 0)
            {
                return Task.CompletedTask;
            }

            entry.TryAdvance(battle.Status, battle.Round);
        }

        return _publishStarted(BattleResponse.From(battle));
    }

    private async Task<BattleResponse?> HandleWatchSubscribeAsync(
        Guid battleId,
        WatchedBattle entry,
        string connectionId,
        BattleState state,
        CancellationToken cancellationToken)
    {
        if (state.Status == BattleStatus.Created)
        {
            var snapshot = await _findSnapshot(battleId, cancellationToken);
            var response = snapshot is not null ? BattleResponse.From(snapshot) : null;

            bool notifyExisting = false;
            lock (_gate)
            {
                entry.Connections.Remove(connectionId);
                RemoveConnectionIndexUnderGate(connectionId, battleId);

                if (response is not null && entry.Connections.Count > 0)
                {
                    notifyExisting = entry.TryAdvance(BattleStatus.Completed, response.Round);
                }

                RemoveEntryUnderGate(battleId, entry);
            }

            if (notifyExisting && response is not null)
            {
                await _publishDelta(BattleEventDto.CatchUp(response));
            }

            return response;
        }

        var current = BattleResponse.From(state);
        if (state.Status == BattleStatus.Completed)
        {
            bool notifyExisting = false;
            lock (_gate)
            {
                entry.Connections.Remove(connectionId);
                RemoveConnectionIndexUnderGate(connectionId, battleId);

                if (entry.Connections.Count > 0)
                {
                    notifyExisting = entry.TryAdvance(BattleStatus.Completed, current.Round);
                }

                RemoveEntryUnderGate(battleId, entry);
            }

            if (notifyExisting)
            {
                await _publishDelta(BattleEventDto.CatchUp(current));
            }

            return current;
        }

        bool hasOtherWatchers;
        lock (_gate)
        {
            hasOtherWatchers = entry.Connections.Count > 1
                || (entry.Connections.Count == 1 && !entry.Connections.Contains(connectionId));
        }

        await ReconcileLiveStateAsync(entry, current, allowCatchUp: hasOtherWatchers);
        return current;
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "A failed renewal during a silo failover or transient cold-store outage must be logged and retried on the next tick.")]
    private async Task RenewOneAsync(Guid battleId, WatchedBattle entry, CancellationToken cancellationToken) =>
        await entry.RunSerializedAsync(_gate, async () =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            lock (_gate)
            {
                if (entry.Removed || entry.Connections.Count == 0)
                {
                    return;
                }

                if (entry.HasState && entry.LastStatus == BattleStatus.Completed)
                {
                    RemoveEntryUnderGate(battleId, entry);
                    return;
                }
            }

            try
            {
                var state = await _subscribe(battleId, _observer.Value);

                if (state.Status == BattleStatus.Created)
                {
                    var snapshot = await _findSnapshot(battleId, cancellationToken);
                    var completed = snapshot is not null ? BattleResponse.From(snapshot) : null;
                    await DeliverFinalAndStopAsync(battleId, entry, completed);
                    return;
                }

                var current = BattleResponse.From(state);
                if (state.Status == BattleStatus.Completed)
                {
                    await DeliverFinalAndStopAsync(battleId, entry, current);
                    return;
                }

                await ReconcileLiveStateAsync(entry, current, allowCatchUp: true);
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                Log.RenewalFailed(_logger, exception, battleId);
            }
        });

    private async Task DeliverFinalAndStopAsync(Guid battleId, WatchedBattle entry, BattleResponse? completed)
    {
        bool shouldPublish = false;
        lock (_gate)
        {
            if (entry.Removed)
            {
                return;
            }

            if (completed is not null && entry.Connections.Count > 0)
            {
                shouldPublish = entry.TryAdvance(BattleStatus.Completed, completed.Round);
            }

            RemoveEntryUnderGate(battleId, entry);
        }

        if (shouldPublish && completed is not null)
        {
            await _publishDelta(BattleEventDto.CatchUp(completed));
        }
    }

    private async Task ReconcileLiveStateAsync(WatchedBattle entry, BattleResponse current, bool allowCatchUp)
    {
        bool sendStarted = false;
        bool sendRoundCatchUp = false;

        lock (_gate)
        {
            if (!entry.HasState)
            {
                entry.TryAdvance(current.Status, current.Round);
                return;
            }

            if (!entry.IsAhead(current.Status, current.Round))
            {
                return;
            }

            var previousStatus = entry.LastStatus;
            entry.TryAdvance(current.Status, current.Round);

            if (!allowCatchUp)
            {
                return;
            }

            if (previousStatus == BattleStatus.WaitingForPlayers && current.Status == BattleStatus.InProgress)
            {
                sendStarted = true;
            }
            else if (current.Status == BattleStatus.InProgress)
            {
                sendRoundCatchUp = true;
            }
        }

        if (sendStarted)
        {
            await _publishStarted(current);
        }
        else if (sendRoundCatchUp)
        {
            await _publishDelta(BattleEventDto.CatchUp(current));
        }
    }

    private async Task DetachAsync(
        Guid battleId,
        WatchedBattle entry,
        string connectionId,
        bool unsubscribeIfEmpty)
    {
        bool shouldUnsubscribe;
        lock (_gate)
        {
            entry.Connections.Remove(connectionId);
            RemoveConnectionIndexUnderGate(connectionId, battleId);

            if (entry.Removed || entry.Connections.Count > 0)
            {
                return;
            }

            // Completed grains already cleared their observers and
            // deactivated; skip the RPC so we do not wake them up.
            // An entry that already observed live state still holds an
            // active grain subscription even if the failing caller
            // cancelled before its own subscribe call.
            if ((!unsubscribeIfEmpty && !entry.HasState)
                || (entry.HasState && entry.LastStatus == BattleStatus.Completed))
            {
                entry.Removed = true;
                _watched.Remove(battleId);
                return;
            }

            shouldUnsubscribe = true;
        }

        if (shouldUnsubscribe)
        {
            await TryUnsubscribeAsync(battleId);

            lock (_gate)
            {
                if (!entry.Removed && entry.Connections.Count == 0)
                {
                    entry.Removed = true;
                    _watched.Remove(battleId);
                }
            }
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "A failed unsubscribe leaves no leak: the grain expires unrenewed observers.")]
    private async Task TryUnsubscribeAsync(Guid battleId)
    {
        if (!_observer.IsValueCreated)
        {
            return;
        }

        try
        {
            await _unsubscribe(battleId, _observer.Value);
        }
        catch (Exception exception)
        {
            Log.UnsubscribeFailed(_logger, exception, battleId);
        }
    }

    private void RemoveEntryUnderGate(Guid battleId, WatchedBattle entry)
    {
        if (entry.Removed)
        {
            return;
        }

        foreach (var connectionId in entry.Connections)
        {
            RemoveConnectionIndexUnderGate(connectionId, battleId);
        }

        entry.Connections.Clear();
        entry.Removed = true;
        _watched.Remove(battleId);
    }

    private void RemoveConnectionIndexUnderGate(string connectionId, Guid battleId)
    {
        if (_connections.TryGetValue(connectionId, out var battles))
        {
            battles.Remove(battleId);
            if (battles.Count == 0)
            {
                _connections.Remove(connectionId);
            }
        }
    }
}
