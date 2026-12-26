using Battles.Features.GetBattle;
using Battles.Grains.Abstractions;
using Battles.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Runtime;
using Orleans.Runtime.Placement;
using Xunit;
using Xunit.Sdk;

namespace OrleansMonsterArena.Tests;

/// <summary>
/// Two silos in one cluster on Table Storage, one of which crashes:
/// its battles go on from their last stored round on the other one,
/// with a human in them or not.
/// </summary>
/// <param name="azurite">The Table Storage both silos share.</param>
/// <param name="sql">The SQL Server both silos share.</param>
[Collection(IntegrationCollectionDefinition.Name)]
[Trait("Category", TestCategories.Integration)]
public sealed class SiloCrashTests(AzuriteFixture azurite, SqlServerFixture sql) : IClassFixture<AzuriteFixture>
{
    // Never passes during the test: a battle that goes on does so
    // because of the human's move, not because the time ran out.
    private static readonly TimeSpan TurnDeadline = TimeSpan.FromMinutes(5);

    // Slow enough to crash the silo in the middle of the bots' battle.
    private static readonly TimeSpan BotRoundInterval = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan BootLimit = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan PlacementLimit = TimeSpan.FromSeconds(15);

    // The survivor has to miss a few probes before it declares the
    // other silo dead.
    private static readonly TimeSpan FailoverLimit = TimeSpan.FromSeconds(60);

    // The failover, and up to a minute until the reminder's next tick.
    private static readonly TimeSpan WakeUpLimit = TimeSpan.FromSeconds(120);

    // Two monsters a side: one action per side fells at most one
    // monster each, so a battle is still running after round 1.
    private static readonly string[] Pair = ["lava-crab", "moss-golem"];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CrashSilo_BattlesInProgress_GoOnFromTheirLastStoredRound()
    {
        // Arrange: a cluster of two, and two battles on the silo that
        // is about to crash.
        var database = sql.ConnectionStringFor("SiloCrashTests");
        await using var survivor = AppHostFixture.CreateFactory(database, azurite.ConnectionString, TurnDeadline);
        using var client = survivor.CreateClient();
        var driver = new HttpBattleDriver(client);
        await using var doomed = new AppHostProcess(
            database, azurite.ConnectionString, TurnDeadline, BotRoundInterval);
        var grains = survivor.Services.GetRequiredService<IGrainFactory>();
        var doomedSilo = await JoinedSiloAsync(grains, doomed);

        var withHuman = await StartOnAsync(grains, doomedSilo, Side("player-1", isBot: false), Side("bot-1", isBot: true));
        var onlyBots = await StartOnAsync(grains, doomedSilo, Side("bot-1", isBot: true), Side("bot-2", isBot: true));

        var humanBefore = await driver.StrikeAsync(withHuman, "player-1");
        Assert.Equal(2, humanBefore.Round);
        var botsBefore = await WaitAsync(
            () => driver.GetAsync(onlyBots), battle => battle.Round >= 2, BootLimit);
        Assert.Equal(BattleStatus.InProgress, botsBefore.Status);

        // Act
        await doomed.CrashAsync();

        // Assert: the human's battle stands where it stood, and can be
        // played to its end.
        var humanAfter = await WaitAsync(() => driver.GetAsync(withHuman), _ => true, FailoverLimit);
        Assert.Equal(BattleStatus.InProgress, humanAfter.Status);
        Assert.Equal(humanBefore.Round, humanAfter.Round);
        Assert.Equal(humanBefore.TurnDeadline, humanAfter.TurnDeadline);
        Assert.Equal(HitPoints(humanBefore), HitPoints(humanAfter));
        BattleAssert.Decided(await driver.PlayToTheEndAsync(withHuman));

        // Assert: the bots' battle ends on its own. Only the cold store
        // is asked, since a call to the grain would wake the battle.
        var snapshots = survivor.Services.GetRequiredService<BattleSnapshotReadRepository>();
        var botsAfter = await WaitAsync(
            () => snapshots.FindAsync(onlyBots, Cancellation), snapshot => snapshot is not null, WakeUpLimit);
        Assert.NotNull(botsAfter);
        Assert.NotNull(botsAfter.WinnerId);
        Assert.True(botsAfter.Round >= botsBefore.Round);
    }

    private static ParticipantSetup Side(string id, bool isBot) => new(id, isBot, [.. Pair]);

    private static List<int> HitPoints(BattleResponse battle) =>
        [.. battle.Combatants.Select(combatant => combatant.HitPoints)];

    // The address of the second silo, once the cluster knows it.
    private static async Task<SiloAddress> JoinedSiloAsync(IGrainFactory grains, AppHostProcess host)
    {
        var management = grains.GetGrain<IManagementGrain>(0);
        try
        {
            var joined = await WaitAsync(
                async () =>
                {
                    Assert.False(host.HasExited, "The second host did not start.");
                    var active = await management.GetHosts(onlyActive: true);
                    return active.Keys.SingleOrDefault(silo => silo.Endpoint.Port == AppHostProcess.SiloPort);
                },
                silo => silo is not null,
                BootLimit);

            return joined!;
        }
        catch (XunitException exception)
        {
            throw FailException.ForFailure($"{exception.Message}{Environment.NewLine}{host.Output}");
        }
    }

    // Starts a battle that runs on the given silo. The hint is only a
    // wish: a silo that has just joined is active before the others
    // place grains on it, and until then they ignore the hint. A battle
    // that ended up elsewhere is left alone and another one started.
    private static async Task<Guid> StartOnAsync(IGrainFactory grains, SiloAddress silo, params ParticipantSetup[] sides)
    {
        var management = grains.GetGrain<IManagementGrain>(0);
        var giveUp = DateTimeOffset.UtcNow + PlacementLimit;
        while (DateTimeOffset.UtcNow < giveUp)
        {
            var battleId = Guid.NewGuid();
            var battle = grains.GetGrain<ILiveBattleGrain>(battleId);
            RequestContext.Set(IPlacementDirector.PlacementHintKey, silo);
            try
            {
                await battle.StartAsync(new BattleSetup(TestArenas.Volcano, [.. sides]));
            }
            finally
            {
                RequestContext.Clear();
            }

            if (silo.Equals(await management.GetActivationAddress(battle)))
            {
                return battleId;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(200), Cancellation);
        }

        throw FailException.ForFailure($"No battle was placed on {silo} within {PlacementLimit}.");
    }

    // Polls until the condition holds. A failed request counts as "not
    // yet": until the crash is noticed, calls still go to the dead silo.
    private static async Task<T> WaitAsync<T>(Func<Task<T>> read, Func<T, bool> condition, TimeSpan limit)
    {
        var giveUp = DateTimeOffset.UtcNow + limit;
        Exception? lastFailure = null;
        while (DateTimeOffset.UtcNow < giveUp)
        {
            try
            {
                var value = await read();
                if (condition(value))
                {
                    return value;
                }
            }
            catch (HttpRequestException exception)
            {
                lastFailure = exception;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(200), Cancellation);
        }

        throw FailException.ForFailure($"The condition was not met within {limit}. Last failure: {lastFailure}");
    }
}
