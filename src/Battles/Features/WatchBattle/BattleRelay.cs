using System.Diagnostics.CodeAnalysis;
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
    private readonly IGrainFactory _grains;
    private readonly BattleSnapshotReadRepository _snapshots;
    private readonly BattleEventPublisher _publisher;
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
    {
        _grains = grains;
        _snapshots = snapshots;
        _publisher = publisher;
        _logger = logger;
        _observer = new Lazy<IBattleObserver>(
            () => _grains.CreateObjectReference<IBattleObserver>(this),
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
        WatchedBattle entry;
        bool wasAlreadyWatched;
        lock (_gate)
        {
            if (!_watched.TryGetValue(battleId, out entry!))
            {
                entry = new WatchedBattle();
                _watched[battleId] = entry;
                wasAlreadyWatched = false;
            }
            else
            {
                wasAlreadyWatched = entry.Connections.Count > 0;
            }

            entry.Connections.Add(connectionId);
            if (!_connections.TryGetValue(connectionId, out var battles))
            {
                battles = [];
                _connections[connectionId] = battles;
            }

            battles.Add(battleId);
        }

        return await entry.RunSerializedAsync(_gate, async () =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            bool removed;
            lock (_gate)
            {
                removed = entry.Removed;
            }

            if (removed)
            {
                return await ReadCompletedOrCurrentAsync(battleId, cancellationToken);
            }

            BattleState state;
            try
            {
                state = await _grains.GetGrain<ILiveBattleGrain>(battleId).SubscribeAsync(_observer.Value);
            }
            catch
            {
                await DetachAndUnsubscribeIfEmptyAsync(battleId, entry, connectionId);
                throw;
            }

            return await HandleWatchSubscribeAsync(
                battleId, entry, connectionId, wasAlreadyWatched, state, cancellationToken);
        });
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

        await entry.RunSerializedAsync(_gate, () => DetachAndUnsubscribeIfEmptyAsync(battleId, entry, connectionId));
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

        foreach (var (battleId, entry) in snapshot)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await RenewOneAsync(battleId, entry, cancellationToken);
        }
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

        return _publisher.PublishAsync(BattleEventDto.From(delta));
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

        return _publisher.PublishStartedAsync(BattleResponse.From(battle));
    }

    private async Task<BattleResponse?> HandleWatchSubscribeAsync(
        Guid battleId,
        WatchedBattle entry,
        string connectionId,
        bool wasAlreadyWatched,
        BattleState state,
        CancellationToken cancellationToken)
    {
        if (state.Status == BattleStatus.Created)
        {
            var snapshot = await _snapshots.FindAsync(battleId, cancellationToken);
            var response = snapshot is not null ? BattleResponse.From(snapshot) : null;

            bool notifyExisting = false;
            lock (_gate)
            {
                entry.Connections.Remove(connectionId);
                RemoveConnectionIndexUnderGate(connectionId, battleId);

                if (wasAlreadyWatched && response is not null && entry.Connections.Count > 0)
                {
                    notifyExisting = entry.TryAdvance(BattleStatus.Completed, response.Round);
                }

                RemoveEntryUnderGate(battleId, entry);
            }

            if (notifyExisting && response is not null)
            {
                await _publisher.PublishAsync(BattleEventDto.CatchUp(response));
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

                if (wasAlreadyWatched && entry.Connections.Count > 0)
                {
                    notifyExisting = entry.TryAdvance(BattleStatus.Completed, current.Round);
                }

                RemoveEntryUnderGate(battleId, entry);
            }

            if (notifyExisting)
            {
                await _publisher.PublishAsync(BattleEventDto.CatchUp(current));
            }

            return current;
        }

        await ReconcileLiveStateAsync(entry, current, allowCatchUp: wasAlreadyWatched);
        return current;
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "A failed renewal during a silo failover must be logged and retried on the next tick.")]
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

            BattleState state;
            try
            {
                state = await _grains.GetGrain<ILiveBattleGrain>(battleId).SubscribeAsync(_observer.Value);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                Log.RenewalFailed(_logger, exception, battleId);
                return;
            }

            if (state.Status == BattleStatus.Created)
            {
                var snapshot = await _snapshots.FindAsync(battleId, cancellationToken);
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
            await _publisher.PublishAsync(BattleEventDto.CatchUp(completed));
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

            if (!allowCatchUp || !entry.IsAhead(current.Status, current.Round))
            {
                return;
            }

            var previousStatus = entry.LastStatus;
            entry.TryAdvance(current.Status, current.Round);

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
            await _publisher.PublishStartedAsync(current);
        }
        else if (sendRoundCatchUp)
        {
            await _publisher.PublishAsync(BattleEventDto.CatchUp(current));
        }
    }

    private async Task DetachAndUnsubscribeIfEmptyAsync(Guid battleId, WatchedBattle entry, string connectionId)
    {
        bool empty;
        lock (_gate)
        {
            entry.Connections.Remove(connectionId);
            RemoveConnectionIndexUnderGate(connectionId, battleId);

            if (entry.Removed || entry.Connections.Count > 0)
            {
                return;
            }

            empty = true;
        }

        if (empty)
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
            await _grains.GetGrain<ILiveBattleGrain>(battleId).UnsubscribeAsync(_observer.Value);
        }
        catch (Exception exception)
        {
            Log.UnsubscribeFailed(_logger, exception, battleId);
        }
    }

    private async Task<BattleResponse?> ReadCompletedOrCurrentAsync(Guid battleId, CancellationToken cancellationToken)
    {
        var state = await _grains.GetGrain<ILiveBattleGrain>(battleId).GetStateAsync();
        if (state.Status != BattleStatus.Created)
        {
            return BattleResponse.From(state);
        }

        return await _snapshots.FindAsync(battleId, cancellationToken) is { } snapshot
            ? BattleResponse.From(snapshot)
            : null;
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
