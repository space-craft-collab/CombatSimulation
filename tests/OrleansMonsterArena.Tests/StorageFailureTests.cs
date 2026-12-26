using System.Collections.Immutable;
using Battles.Features.GetBattle;
using Battles.Grains.Abstractions;
using Battles.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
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
public sealed class StorageFailureTests(FailingStorageHostFixture host) : IClassFixture<FailingStorageHostFixture>
{
    private const string BattleState = "battle";

    private static readonly ImmutableArray<string> Pair = ["lava-crab", "moss-golem"];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private IGrainFactory Grains => host.Services.GetRequiredService<IGrainFactory>();

    private GrainBattleDriver Driver => new(host.Services);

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
        // Arrange
        var battleId = await CreateAsync(new("bot-1", true, Pair), new("bot-2", true, Pair));

        // Act
        host.Storage.FailNextWrite(BattleState);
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
