using System.Collections.Immutable;
using Battles.Features.GetBattle;
using Battles.Grains.Abstractions;
using Battles.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Runtime;
using Players.Infrastructure;
using Xunit;

namespace OrleansMonsterArena.Tests;

/// <summary>
/// Table Storage failing in mid-battle: a round that could not be
/// stored did not happen and can be played again, and a completed
/// battle whose hot state cannot be cleared still counts once.
/// </summary>
/// <param name="host">The host whose grain storage fails on request.</param>
[Collection(IntegrationCollectionDefinition.Name)]
public sealed class StorageFailureTests(FailingStorageHostFixture host)
    : IClassFixture<FailingStorageHostFixture>, IDisposable
{
    private const string BattleState = "battle";

    private static readonly ImmutableArray<string> Pair = ["lava-crab", "moss-golem"];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private IGrainFactory Grains => host.Services.GetRequiredService<IGrainFactory>();

    private GrainBattleDriver Driver => new(host.Services);

    /// <inheritdoc />
    public void Dispose()
    {
        host.Storage.Reset();
        host.Clock.Reset();
    }

    [Fact]
    public async Task SubmitActionAsync_RoundCannotBeStored_LeavesTheBattleWhereItStood()
    {
        // Arrange
        var battleId = await CreateAsync(new("player-1", false, Pair), new("bot", true, Pair));
        var before = await Driver.ReadAsync(battleId);
        host.Storage.FailNextWrite(BattleState);

        // Act
        await Assert.ThrowsAnyAsync<Exception>(() => StrikeAsync(battleId, targetSlot: 2));

        // Assert
        Assert.True(host.Storage.HasFailed);
        var after = await Driver.ReadAsync(battleId);
        Assert.Equal(BattleStatus.InProgress, after.Status);
        Assert.Equal(before.Round, after.Round);
        Assert.Equal(before.TurnDeadline, after.TurnDeadline);
        Assert.Equal(HitPoints(before), HitPoints(after));
    }

    [Fact]
    public async Task SubmitActionAsync_AnotherMoveAfterAFailedRound_BringsEveryMonsterInLine()
    {
        // Arrange: the failed round struck slot 2, and its monster
        // grain was told so before the battle could not be stored.
        var battleId = await CreateAsync(new("player-1", false, Pair), new("bot", true, Pair));
        var before = await Driver.ReadAsync(battleId);
        host.Storage.FailNextWrite(BattleState);
        await Assert.ThrowsAnyAsync<Exception>(() => StrikeAsync(battleId, targetSlot: 2));
        Assert.NotEqual(before.Combatants[2].HitPoints, await MonsterHitPointsAsync(battleId, 2));

        // Act: the same round again, with a move that spares slot 2.
        await StrikeAsync(battleId, targetSlot: 3);

        // Assert
        var after = await Driver.ReadAsync(battleId);
        Assert.Equal(before.Round + 1, after.Round);
        Assert.Equal(before.Combatants[2].HitPoints, after.Combatants[2].HitPoints);
        Assert.True(after.Combatants[3].HitPoints < before.Combatants[3].HitPoints);
        foreach (var combatant in after.Combatants)
        {
            Assert.Equal(combatant.HitPoints, await MonsterHitPointsAsync(battleId, combatant.Slot));
        }
    }

    [Fact]
    public async Task BotLoop_RoundCannotBeStored_PlaysOnToTheEnd()
    {
        // Arrange: skip the initial StartAsync write so the first
        // bot-loop round fails deterministically regardless of timing.
        host.Storage.FailNextWrite(BattleState, skip: 1);
        var battleId = await CreateAsync(new("bot-1", true, Pair), new("bot-2", true, Pair));

        // Act
        var end = await Driver.WaitForAsync(battleId, battle => battle.Status == BattleStatus.Completed);

        // Assert
        Assert.True(host.Storage.HasFailed);
        BattleAssert.Decided(end);
    }

    [Fact]
    public async Task HandOver_HotStateCannotBeCleared_CountsTheBattleOnceAndKeepsItCompleted()
    {
        // Arrange
        var player = $"player-{Guid.NewGuid():N}";
        var arena = Grains.GetGrain<IArenaGrain>($"test-{Guid.NewGuid()}");
        var battleId = await arena.CreateBattleAsync([new(player, false, Pair), new("bot", true, Pair)]);
        host.Storage.FailNextClear(BattleState);

        // Act: the failure must not reach the player who ends the battle.
        var end = await Driver.PlayToTheEndAsync(battleId);

        // Assert
        Assert.True(host.Storage.HasFailed);
        BattleAssert.Decided(end);
        var snapshot = await host.Services.GetRequiredService<BattleSnapshotReadRepository>()
            .FindAsync(battleId, Cancellation);
        Assert.NotNull(snapshot);
        Assert.Equal(end.WinnerId, snapshot.WinnerId);
        var stats = await host.Services.GetRequiredService<PlayerStatsReadRepository>()
            .FindAsync(player, Cancellation);
        Assert.NotNull(stats);
        Assert.Equal(1, stats.Wins + stats.Losses);

        // Assert: the state left behind is over for everyone.
        var hot = await Grains.GetGrain<ILiveBattleGrain>(battleId).GetStateAsync();
        Assert.Equal(BattleStatus.Completed, hot.Status);
        Assert.Empty(await arena.GetBattlesAsync());
    }

    [Fact]
    public async Task SubmitActionAsync_CompletingRoundCannotBeStored_KeepsDeadlineReminder()
    {
        // Arrange: weaken the bot's sole monster until one more strike finishes it.
        var battleId = await CreateAsync(
            new("player-1", false, ["moss-golem", "lava-crab", "ember-fox"]),
            new("bot", true, ["ember-fox"]));
        var state = await Driver.ReadAsync(battleId);
        while (state.Combatants[3].HitPoints > 10)
        {
            state = await Driver.StrikeAsync(battleId, "player-1");
        }

        Assert.Equal(BattleStatus.InProgress, state.Status);
        Assert.InRange(state.Combatants[3].HitPoints, 1, 10);
        host.Storage.FailNextWrite(BattleState);

        // Act
        await Assert.ThrowsAnyAsync<Exception>(() => Driver.StrikeAsync(battleId, "player-1"));

        // Assert: rolling back a failed completing round must not drop the deadline reminder.
        Assert.True(host.Storage.HasFailed);
        var grain = Grains.GetGrain<ILiveBattleGrain>(battleId);
        var reminders = host.Services.GetRequiredService<IReminderTable>();
        Assert.NotNull(await reminders.ReadRow(grain.GetGrainId(), "deadline", Cancellation));

        // Prove the same strike actually completes the battle once storage recovers.
        var completed = await Driver.StrikeAsync(battleId, "player-1");
        Assert.Equal(BattleStatus.Completed, completed.Status);
    }

    [Fact]
    public async Task ReceiveReminder_AbandonCannotBeStored_RollsBackAndKeepsReminder()
    {
        // Arrange
        var arena = Grains.GetGrain<IArenaGrain>($"test-{Guid.NewGuid()}");
        var battleId = await arena.OpenBattleAsync(new("player-1", false, ["lava-crab"]));
        var grain = Grains.GetGrain<ILiveBattleGrain>(battleId);

        try
        {
            host.Clock.Advance(TimeSpan.FromMinutes(6));
            host.Storage.FailNextWrite(BattleState);

            // Act
            await Assert.ThrowsAnyAsync<Exception>(
                () => grain.AsReference<IRemindable>().ReceiveReminder("deadline", default, Cancellation));

            // Assert: state is still WaitingForPlayers and the reminder is still registered.
            Assert.True(host.Storage.HasFailed);
            var afterFailure = await grain.GetStateAsync();
            Assert.Equal(BattleStatus.WaitingForPlayers, afterFailure.Status);
            var reminders = host.Services.GetRequiredService<IReminderTable>();
            Assert.NotNull(await reminders.ReadRow(grain.GetGrainId(), "deadline", Cancellation));

            // Act: a retry now succeeds and abandons the battle.
            await grain.AsReference<IRemindable>().ReceiveReminder("deadline", default, Cancellation);
            var final = await Driver.ReadAsync(battleId);
            Assert.Equal(BattleStatus.Completed, final.Status);
            Assert.Null(final.WinnerId);
        }
        finally
        {
            host.Clock.Reset();
        }
    }

    [Fact]
    public async Task SubmitActionAsync_PartialRoundCannotBeStored_AllowsRetry()
    {
        // Arrange: two humans, so player-1's move only persists PendingActions.
        var battleId = await CreateAsync(new("player-1", false, Pair), new("player-2", false, Pair));
        host.Storage.FailNextWrite(BattleState);

        // Act
        await Assert.ThrowsAnyAsync<Exception>(() => StrikeAsync(battleId, targetSlot: 2));

        // Assert: retrying the same move must succeed instead of failing with "already acted".
        Assert.True(host.Storage.HasFailed);
        await StrikeAsync(battleId, targetSlot: 2);
        var state = await Driver.ReadAsync(battleId);
        Assert.Equal(BattleStatus.InProgress, state.Status);
        Assert.Equal(1, state.Round);
    }

    [Fact]
    public async Task JoinAsync_CannotBeStored_RollsBackAndAllowsRetry()
    {
        // Arrange
        var arena = Grains.GetGrain<IArenaGrain>($"test-{Guid.NewGuid()}");
        var battleId = await arena.OpenBattleAsync(new("player-1", false, Pair));
        var battle = Grains.GetGrain<ILiveBattleGrain>(battleId);
        host.Storage.FailNextWrite(BattleState);

        // Act
        await Assert.ThrowsAnyAsync<Exception>(() => battle.JoinAsync(new("player-2", false, Pair)));

        // Assert: the seat is still open and retrying JoinAsync succeeds.
        Assert.True(host.Storage.HasFailed);
        var afterFailure = await battle.GetStateAsync();
        Assert.Equal(BattleStatus.WaitingForPlayers, afterFailure.Status);
        Assert.Equal(2, afterFailure.Combatants.Length);

        await battle.JoinAsync(new("player-2", false, Pair));
        var started = await battle.GetStateAsync();
        Assert.Equal(BattleStatus.InProgress, started.Status);
        Assert.Equal(4, started.Combatants.Length);
    }

    [Fact]
    public async Task SubmitActionAsync_WriteAndRollbackReadFail_DeactivatesInsteadOfKeepingCorruptedState()
    {
        // Arrange: simulate a brief storage outage where both write and rollback read fail.
        var battleId = await CreateAsync(new("player-1", false, Pair), new("bot", true, Pair));
        var before = await Driver.ReadAsync(battleId);
        host.Storage.FailNextWrite(BattleState);
        host.Storage.FailNextRead(BattleState);

        // Act
        await Assert.ThrowsAnyAsync<Exception>(() => StrikeAsync(battleId, targetSlot: 2));

        // Assert: once storage is back, the next call sees the persisted round, not the unstored one.
        Assert.True(host.Storage.HasFailed);
        var after = await Driver.ReadAsync(battleId);
        Assert.Equal(before.Round, after.Round);
        Assert.Equal(HitPoints(before), HitPoints(after));
    }

    [Fact]
    public async Task InitializeAsync_MonsterWriteFails_AllowsRetry()
    {
        // Arrange
        var monster = Grains.GetGrain<IMonsterInstanceGrain>($"{Guid.NewGuid()}:0");
        var stats = new MonsterStats("ember-fox", 40, 14, 4, 12);
        host.Storage.FailNextWrite("monster");

        // Act
        await Assert.ThrowsAnyAsync<Exception>(() => monster.InitializeAsync(stats));

        // Assert
        Assert.True(host.Storage.HasFailed);
        await monster.InitializeAsync(stats);
        var snapshot = await monster.GetSnapshotAsync();
        Assert.Equal(40, snapshot.HitPoints);
    }

    [Fact]
    public async Task SetHitPointsAsync_MonsterWriteFails_RestoresPreviousHitPoints()
    {
        // Arrange
        var monster = Grains.GetGrain<IMonsterInstanceGrain>($"{Guid.NewGuid()}:0");
        await monster.InitializeAsync(new MonsterStats("ember-fox", 40, 14, 4, 12));
        host.Storage.FailNextWrite("monster");

        // Act
        await Assert.ThrowsAnyAsync<Exception>(() => monster.SetHitPointsAsync(10));

        // Assert
        Assert.True(host.Storage.HasFailed);
        Assert.Equal(40, (await monster.GetSnapshotAsync()).HitPoints);
    }

    [Fact]
    public async Task GetBattlesAsync_PruneWriteFails_RetriesPruneOnNextCall()
    {
        // Arrange: play one battle to completion so GetBattlesAsync has to prune it.
        var arena = Grains.GetGrain<IArenaGrain>($"test-{Guid.NewGuid()}");
        var battleId = await arena.CreateBattleAsync(
            [new("player-1", false, ["ember-fox", "lava-crab", "moss-golem"]), new("bot", true, ["frost-owl"])]);
        await Driver.PlayToTheEndAsync(battleId);
        host.Storage.FailNextWrite("arena");

        // Act: first prune fails.
        await Assert.ThrowsAnyAsync<Exception>(() => arena.GetBattlesAsync());
        Assert.True(host.Storage.HasFailed);

        // Assert: the finished battle was restored in memory, so the next call retries writing to storage.
        host.Storage.FailNextWrite("arena");
        await Assert.ThrowsAnyAsync<Exception>(() => arena.GetBattlesAsync());
        Assert.True(host.Storage.HasFailed);

        // Act: now storage succeeds and the arena list is clean.
        Assert.Empty(await arena.GetBattlesAsync());
    }

    private static List<int> HitPoints(BattleResponse battle) =>
        [.. battle.Combatants.Select(combatant => combatant.HitPoints)];

    private Task<Guid> CreateAsync(ParticipantSetup first, ParticipantSetup second) =>
        Grains.GetGrain<IArenaGrain>($"test-{Guid.NewGuid()}").CreateBattleAsync([first, second]);

    private Task StrikeAsync(Guid battleId, int targetSlot) =>
        Grains.GetGrain<ILiveBattleGrain>(battleId)
            .SubmitActionAsync(new BattleAction("player-1", 0, targetSlot, BattleRounds.Strike));

    private async Task<int> MonsterHitPointsAsync(Guid battleId, int slot) =>
        (await Grains.GetGrain<IMonsterInstanceGrain>($"{battleId}:{slot}").GetSnapshotAsync()).HitPoints;
}
