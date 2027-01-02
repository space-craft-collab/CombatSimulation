using System.Collections.Concurrent;
using Battles.Domain;
using Battles.Features.GetBattle;
using Battles.Features.WatchBattle;
using Battles.Grains.Abstractions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace OrleansMonsterArena.Tests;

/// <summary>
/// Deterministic concurrency and failure-path unit tests for
/// <see cref="BattleRelay"/> (ADR-0014), using its delegate seam
/// (ADR-0010).
/// </summary>
public sealed class BattleRelayTests
{
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(5);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task WatchAsync_CancelledBeforeSubscribe_DoesNotLeakSubscription()
    {
        // Arrange
        var battleId = Guid.NewGuid();
        var subscribeCalls = 0;
        var relay = CreateRelay(
            subscribe: (id, _) =>
            {
                Interlocked.Increment(ref subscribeCalls);
                return Task.FromResult(LiveState(id, round: 1));
            });
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => relay.WatchAsync(battleId, "conn-1", cancelled.Token));

        await relay.RenewAllAsync(Cancellation);
        Assert.Equal(0, subscribeCalls);
    }

    [Fact]
    public async Task WatchAsync_CancelledWhileQueued_CleansUpConnectionAndAllowsUnsubscribe()
    {
        // Arrange: conn-1 watches, renewal blocks the queue, and conn-2
        // cancels while waiting for its turn.
        var battleId = Guid.NewGuid();
        var renewalStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseRenewal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var subscribeCalls = 0;
        var unsubscribeCalls = 0;

        var relay = CreateRelay(
            subscribe: async (id, _) =>
            {
                if (Interlocked.Increment(ref subscribeCalls) == 2)
                {
                    renewalStarted.SetResult();
                    await releaseRenewal.Task;
                }

                return LiveState(id, round: 1);
            },
            unsubscribe: (_, _) =>
            {
                Interlocked.Increment(ref unsubscribeCalls);
                return Task.CompletedTask;
            });

        await relay.WatchAsync(battleId, "conn-1", Cancellation);

        var renewalTask = relay.RenewAllAsync(Cancellation);
        await renewalStarted.Task.WaitAsync(WaitLimit, Cancellation);

        using var cts = new CancellationTokenSource();
        var watch2Task = relay.WatchAsync(battleId, "conn-2", cts.Token);
        await cts.CancelAsync();

        // Act: release the queue so conn-2 fails with cancellation,
        // then conn-1 leaves.
        releaseRenewal.SetResult();
        await renewalTask.WaitAsync(WaitLimit, Cancellation);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => watch2Task.WaitAsync(WaitLimit, Cancellation));
        await relay.UnwatchAsync(battleId, "conn-1");

        // Assert: conn-2 was detached, so conn-1 leaving unsubscribes.
        Assert.Equal(1, unsubscribeCalls);
    }

    [Fact]
    public async Task WatchAsync_CancelledAfterQueuedUnwatchOfLastWatcher_UnsubscribesFromGrain()
    {
        // Arrange: conn-1 watches, renewal blocks the queue, conn-1
        // unwatches, then conn-2 queues a watch and cancels before
        // subscribing. conn-1's detach skips unsubscribe because conn-2
        // is present; conn-2's cancelled detach must unsubscribe the
        // live grain subscription left behind by conn-1.
        var battleId = Guid.NewGuid();
        var renewalStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseRenewal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var subscribeCalls = 0;
        var unsubscribeCalls = 0;

        var relay = CreateRelay(
            subscribe: async (id, _) =>
            {
                if (Interlocked.Increment(ref subscribeCalls) == 2)
                {
                    renewalStarted.SetResult();
                    await releaseRenewal.Task;
                }

                return LiveState(id, round: 1);
            },
            unsubscribe: (_, _) =>
            {
                Interlocked.Increment(ref unsubscribeCalls);
                return Task.CompletedTask;
            });

        await relay.WatchAsync(battleId, "conn-1", Cancellation);

        var renewalTask = relay.RenewAllAsync(Cancellation);
        await renewalStarted.Task.WaitAsync(WaitLimit, Cancellation);

        var unwatchTask = relay.UnwatchAsync(battleId, "conn-1");
        using var cts = new CancellationTokenSource();
        var watch2Task = relay.WatchAsync(battleId, "conn-2", cts.Token);
        await cts.CancelAsync();

        // Act
        releaseRenewal.SetResult();
        await renewalTask.WaitAsync(WaitLimit, Cancellation);
        await unwatchTask.WaitAsync(WaitLimit, Cancellation);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => watch2Task.WaitAsync(WaitLimit, Cancellation));

        // Assert
        Assert.Equal(1, unsubscribeCalls);
    }

    [Fact]
    public async Task WatchAsync_SnapshotLookupFails_CleansUpEntryAndDoesNotRenew()
    {
        // Arrange: cleared grain (Created) whose cold-store lookup throws.
        var battleId = Guid.NewGuid();
        var subscribeCalls = 0;
        var relay = CreateRelay(
            subscribe: (id, _) =>
            {
                Interlocked.Increment(ref subscribeCalls);
                return Task.FromResult(CreatedState(id));
            },
            findSnapshot: (_, _) => throw new InvalidOperationException("SQL unavailable"));

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => relay.WatchAsync(battleId, "conn-1", Cancellation));
        Assert.Equal(1, subscribeCalls);

        await relay.RenewAllAsync(Cancellation);
        Assert.Equal(1, subscribeCalls);
    }

    [Fact]
    public async Task WatchAsync_AfterQueuedUnwatchOfSameConnection_SubscribesAndReceivesLiveDeltas()
    {
        // Arrange: conn-1 watches, renewal blocks the per-battle queue,
        // then conn-1 unwatches and immediately watches again.
        var battleId = Guid.NewGuid();
        var renewalStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseRenewal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var subscribeCalls = 0;
        var deltas = new ConcurrentQueue<BattleEventDto>();

        var relay = CreateRelay(
            subscribe: async (id, _) =>
            {
                var call = Interlocked.Increment(ref subscribeCalls);
                if (call == 2)
                {
                    renewalStarted.SetResult();
                    await releaseRenewal.Task;
                }

                return LiveState(id, round: 1);
            },
            publishDelta: delta =>
            {
                deltas.Enqueue(delta);
                return Task.CompletedTask;
            });

        await relay.WatchAsync(battleId, "conn-1", Cancellation);

        var renewalTask = relay.RenewAllAsync(Cancellation);
        await renewalStarted.Task.WaitAsync(WaitLimit, Cancellation);

        var unwatchTask = relay.UnwatchAsync(battleId, "conn-1");
        var rewatchTask = relay.WatchAsync(battleId, "conn-1", Cancellation);

        // Act: let renewal finish so the queued unwatch and rewatch run.
        releaseRenewal.SetResult();
        await Task.WhenAll(renewalTask, unwatchTask, rewatchTask).WaitAsync(WaitLimit, Cancellation);

        await relay.OnRoundResolvedAsync(RoundDelta(battleId, round: 1, BattleStatus.InProgress));

        // Assert: the re-watch subscribed again and live deltas still flow.
        Assert.Equal(3, subscribeCalls);
        var delivered = Assert.Single(deltas);
        Assert.Equal(battleId, delivered.BattleId);
        Assert.Equal(1, delivered.Round);
    }

    [Fact]
    public async Task WatchAsync_NewWatcherJoinsDuringLastWatchersUnsubscribe_DoesNotEmitSpuriousCatchUp()
    {
        // Arrange: conn-1 watches round 1, then starts unwatching while
        // the battle advances to round 2 and conn-2 joins.
        var battleId = Guid.NewGuid();
        var unsubscribeStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseUnsubscribe = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var currentRound = 1;
        var deltas = new ConcurrentQueue<BattleEventDto>();

        var relay = CreateRelay(
            subscribe: (id, _) => Task.FromResult(LiveState(id, round: Volatile.Read(ref currentRound))),
            unsubscribe: async (_, _) =>
            {
                unsubscribeStarted.SetResult();
                await releaseUnsubscribe.Task;
            },
            publishDelta: delta =>
            {
                deltas.Enqueue(delta);
                return Task.CompletedTask;
            });

        await relay.WatchAsync(battleId, "conn-1", Cancellation);

        var unwatchTask = relay.UnwatchAsync(battleId, "conn-1");
        await unsubscribeStarted.Task.WaitAsync(WaitLimit, Cancellation);

        Volatile.Write(ref currentRound, 2);
        var watch2Task = relay.WatchAsync(battleId, "conn-2", Cancellation);

        // Act
        releaseUnsubscribe.SetResult();
        await unwatchTask.WaitAsync(WaitLimit, Cancellation);
        var snapshot = await watch2Task.WaitAsync(WaitLimit, Cancellation);
        await relay.RenewAllAsync(Cancellation);

        // Assert: conn-2 already received round 2, so renewal must not
        // send a catch-up delta for round 1.
        Assert.NotNull(snapshot);
        Assert.Equal(2, snapshot.Round);
        Assert.Empty(deltas);
    }

    [Fact]
    public async Task RenewAllAsync_SnapshotLookupFailsForOneBattle_StillRenewsOtherBattles()
    {
        // Arrange: two watched battles; on renewal, battle1 falls back
        // to SQL and throws while battle2 has advanced one round.
        var battle1 = Guid.NewGuid();
        var battle2 = Guid.NewGuid();
        var battle1Cleared = false;
        var battle2Round = 1;
        var deltas = new ConcurrentQueue<BattleEventDto>();

        var relay = CreateRelay(
            subscribe: (id, _) =>
            {
                if (id == battle1)
                {
                    return Task.FromResult(Volatile.Read(ref battle1Cleared)
                        ? CreatedState(id)
                        : LiveState(id, round: 1));
                }

                return Task.FromResult(LiveState(id, round: Volatile.Read(ref battle2Round)));
            },
            findSnapshot: (_, _) => throw new InvalidOperationException("SQL unavailable"),
            publishDelta: delta =>
            {
                deltas.Enqueue(delta);
                return Task.CompletedTask;
            });

        await relay.WatchAsync(battle1, "conn-1", Cancellation);
        await relay.WatchAsync(battle2, "conn-2", Cancellation);

        Volatile.Write(ref battle1Cleared, true);
        Volatile.Write(ref battle2Round, 2);

        // Act
        await relay.RenewAllAsync(Cancellation);

        // Assert: battle2 still caught up despite battle1's SQL error.
        var delivered = Assert.Single(deltas);
        Assert.Equal(battle2, delivered.BattleId);
        Assert.Equal(1, delivered.Round);
    }

    [Fact]
    public async Task RenewAllAsync_OneBattleStalls_StillRenewsOtherBattlesInParallel()
    {
        // Arrange: two watched battles; during renewal, the first battle
        // blocks until the second battle's renewal also starts.
        var battle1 = Guid.NewGuid();
        var battle2 = Guid.NewGuid();
        var renewing = false;
        var firstBlocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var startedCount = 0;

        var relay = CreateRelay(
            subscribe: async (id, _) =>
            {
                if (Volatile.Read(ref renewing))
                {
                    var order = Interlocked.Increment(ref startedCount);
                    if (order == 1)
                    {
                        firstBlocked.SetResult();
                        await secondStarted.Task.WaitAsync(WaitLimit, Cancellation);
                    }
                    else
                    {
                        secondStarted.SetResult();
                    }
                }

                return LiveState(id, round: 1);
            });

        await relay.WatchAsync(battle1, "conn-1", Cancellation);
        await relay.WatchAsync(battle2, "conn-2", Cancellation);

        // Act & Assert: if RenewAllAsync runs sequentially, the first
        // renewal times out waiting for the second to start.
        Volatile.Write(ref renewing, true);
        await relay.RenewAllAsync(Cancellation).WaitAsync(WaitLimit, Cancellation);

        Assert.True(firstBlocked.Task.IsCompleted);
        Assert.True(secondStarted.Task.IsCompleted);
    }

    [Fact]
    public async Task UnwatchAsync_AfterCompletedDeltaDelivered_DoesNotCallGrainUnsubscribe()
    {
        // Arrange
        var battleId = Guid.NewGuid();
        var unsubscribeCalls = 0;
        var relay = CreateRelay(
            subscribe: (id, _) => Task.FromResult(LiveState(id, round: 1)),
            unsubscribe: (_, _) =>
            {
                Interlocked.Increment(ref unsubscribeCalls);
                return Task.CompletedTask;
            });

        await relay.WatchAsync(battleId, "conn-1", Cancellation);
        await relay.OnRoundResolvedAsync(RoundDelta(battleId, round: 1, BattleStatus.Completed, winnerId: "player-1"));

        // Act
        await relay.UnwatchAsync(battleId, "conn-1");

        // Assert: the grain already cleared observers on completion and
        // deactivated; unwatching must not wake it again.
        Assert.Equal(0, unsubscribeCalls);
    }

    [Fact]
    public async Task OnDisconnectedAsync_LastWatcherDisconnects_UnsubscribesFromGrainAndStopsRenewing()
    {
        // Arrange
        var battleId = Guid.NewGuid();
        var subscribeCalls = 0;
        var unsubscribeCalls = 0;
        var relay = CreateRelay(
            subscribe: (id, _) =>
            {
                Interlocked.Increment(ref subscribeCalls);
                return Task.FromResult(LiveState(id, round: 1));
            },
            unsubscribe: (_, _) =>
            {
                Interlocked.Increment(ref unsubscribeCalls);
                return Task.CompletedTask;
            });

        await relay.WatchAsync(battleId, "conn-1", Cancellation);

        // Act
        await relay.OnDisconnectedAsync("conn-1");
        await relay.RenewAllAsync(Cancellation);

        // Assert
        Assert.Equal(1, unsubscribeCalls);
        Assert.Equal(1, subscribeCalls);
    }

    [Fact]
    public async Task OnDisconnectedAsync_ConnectionWatchingMultipleBattles_UnsubscribesOnlyEmptyBattles()
    {
        // Arrange: conn-1 watches battle1 (alone) and battle2 (shared with conn-2).
        var battle1 = Guid.NewGuid();
        var battle2 = Guid.NewGuid();
        var unsubscribed = new ConcurrentBag<Guid>();
        var deltas = new ConcurrentQueue<BattleEventDto>();
        var relay = CreateRelay(
            unsubscribe: (id, _) =>
            {
                unsubscribed.Add(id);
                return Task.CompletedTask;
            },
            publishDelta: delta =>
            {
                deltas.Enqueue(delta);
                return Task.CompletedTask;
            });

        await relay.WatchAsync(battle1, "conn-1", Cancellation);
        await relay.WatchAsync(battle2, "conn-1", Cancellation);
        await relay.WatchAsync(battle2, "conn-2", Cancellation);

        // Act
        await relay.OnDisconnectedAsync("conn-1");
        await relay.OnRoundResolvedAsync(RoundDelta(battle1, round: 1, BattleStatus.InProgress));
        await relay.OnRoundResolvedAsync(RoundDelta(battle2, round: 1, BattleStatus.InProgress));

        // Assert: battle1 unsubscribed and stops publishing; battle2 stays live for conn-2.
        Assert.Equal([battle1], unsubscribed);
        var delivered = Assert.Single(deltas);
        Assert.Equal(battle2, delivered.BattleId);
    }

    private static BattleRelay CreateRelay(
        Func<Guid, IBattleObserver, Task<BattleState>>? subscribe = null,
        Func<Guid, IBattleObserver, Task>? unsubscribe = null,
        Func<Guid, CancellationToken, Task<BattleSnapshot?>>? findSnapshot = null,
        Func<BattleEventDto, Task>? publishDelta = null,
        Func<BattleResponse, Task>? publishStarted = null) =>
        new(
            subscribe ?? ((id, _) => Task.FromResult(LiveState(id, round: 1))),
            unsubscribe ?? ((_, _) => Task.CompletedTask),
            findSnapshot ?? ((_, _) => Task.FromResult<BattleSnapshot?>(null)),
            publishDelta ?? (_ => Task.CompletedTask),
            publishStarted ?? (_ => Task.CompletedTask),
            observer => observer,
            NullLogger<BattleRelay>.Instance);

    private static BattleState CreatedState(Guid battleId) =>
        new(battleId, string.Empty, BattleStatus.Created, 0, null, null, [], Difficulty.Normal);

    private static BattleState LiveState(Guid battleId, int round) =>
        new(battleId, TestArenas.Volcano, BattleStatus.InProgress, round, null, null, [], Difficulty.Normal);

    private static BattleRoundDelta RoundDelta(
        Guid battleId,
        int round,
        BattleStatus status,
        string? winnerId = null) =>
        new(battleId, round, status, winnerId, null, [], []);
}
