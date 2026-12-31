using System.Threading.Channels;
using Battles.Features.GetBattle;
using Battles.Features.WatchBattle;
using Battles.Grains.Abstractions;
using Battles.Infrastructure;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Runtime;
using Orleans.Runtime.Placement;
using Xunit;
using Xunit.Sdk;

namespace OrleansMonsterArena.Tests;

/// <summary>
/// Two silos in one cluster on Table Storage, one of which crashes:
/// its battles go on from their last stored round on the other one,
/// with a human in them or not, and watchers connected to the
/// surviving silo keep receiving round deltas before and after the
/// crash (ADR-0014).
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

    // Fast enough that the surviving silo's relay restores its
    // subscriptions promptly after failover.
    private static readonly TimeSpan ObserverRenewal = TimeSpan.FromSeconds(1);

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
    public async Task CrashSilo_BattlesInProgress_GoOnFromTheirLastStoredRoundAndKeepWatchersUpdated()
    {
        // Arrange: a cluster of two, and three battles on the silo
        // that is about to crash — a human battle, a watched bot
        // battle, and an unwatched bot battle that must wake via its
        // reminder alone.
        var database = sql.ConnectionStringFor("SiloCrashTests");
        await using var survivor = AppHostFixture.CreateFactory(
            database, azurite.ConnectionString, TurnDeadline, ObserverRenewal);
        using var client = survivor.CreateClient();
        var driver = new HttpBattleDriver(client);
        await using var doomed = new AppHostProcess(
            database, azurite.ConnectionString, TurnDeadline, BotRoundInterval);
        var grains = survivor.Services.GetRequiredService<IGrainFactory>();
        var doomedSilo = await JoinedSiloAsync(grains, doomed);

        var withHuman = await StartOnAsync(grains, doomedSilo, Side("player-1", isBot: false), Side("bot-1", isBot: true));
        var watchedBots = await StartOnAsync(grains, doomedSilo, Side("bot-1", isBot: true), Side("bot-2", isBot: true));
        var onlyBots = await StartOnAsync(grains, doomedSilo, Side("bot-3", isBot: true), Side("bot-4", isBot: true));

        // Watch the two battles from the surviving silo while their
        // grains run on the doomed silo (cross-silo backplane).
        await using var humanWatch = await ConnectAsync(survivor);
        var humanDeltas = Collect(humanWatch);
        await humanWatch.InvokeAsync<BattleResponse>("Watch", withHuman, Cancellation);

        await using var botsWatch = await ConnectAsync(survivor);
        var botDeltas = Collect(botsWatch);
        await botsWatch.InvokeAsync<BattleResponse>("Watch", watchedBots, Cancellation);

        var humanBefore = await driver.StrikeAsync(withHuman, "player-1");
        Assert.Equal(2, humanBefore.Round);
        var crossSiloHuman = await humanDeltas.ReadAsync(Cancellation).AsTask().WaitAsync(BootLimit, Cancellation);
        Assert.Equal(withHuman, crossSiloHuman.BattleId);
        Assert.Equal(1, crossSiloHuman.Round);
        Assert.NotEmpty(crossSiloHuman.Events);

        var crossSiloBot = await botDeltas.ReadAsync(Cancellation).AsTask().WaitAsync(BootLimit, Cancellation);
        Assert.Equal(watchedBots, crossSiloBot.BattleId);
        Assert.NotEmpty(crossSiloBot.Events);

        var botsBefore = await WaitAsync(
            () => driver.GetAsync(onlyBots), battle => battle.Round >= 2, BootLimit);
        Assert.Equal(BattleStatus.InProgress, botsBefore.Status);

        // Act
        await doomed.CrashAsync();

        // Assert: the human's battle stands where it stood, can be
        // played to its end, and the watcher on the surviving silo
        // receives its completion.
        var humanAfter = await WaitAsync(() => driver.GetAsync(withHuman), _ => true, FailoverLimit);
        Assert.Equal(BattleStatus.InProgress, humanAfter.Status);
        Assert.Equal(humanBefore.Round, humanAfter.Round);
        Assert.Equal(humanBefore.TurnDeadline, humanAfter.TurnDeadline);
        Assert.Equal(HitPoints(humanBefore), HitPoints(humanAfter));
        var humanFinal = await driver.PlayToTheEndAsync(withHuman);
        BattleAssert.Decided(humanFinal);

        var humanFinalDelta = await ReadUntilCompletedAsync(humanDeltas, FailoverLimit);
        Assert.Equal(withHuman, humanFinalDelta.BattleId);
        Assert.Equal(humanFinal.Round, humanFinalDelta.Round);
        Assert.Equal(humanFinal.WinnerId, humanFinalDelta.WinnerId);

        // Assert: the watched bots' battle finishes and its watcher
        // receives the completion (live or from SQL on renewal).
        var botsFinalDelta = await ReadUntilCompletedAsync(botDeltas, FailoverLimit);
        Assert.Equal(watchedBots, botsFinalDelta.BattleId);
        Assert.NotNull(botsFinalDelta.WinnerId);

        // Assert: the unwatched bots' battle ends on its own via its
        // reminder. Only the cold store is asked, since a call to the
        // grain would wake the battle.
        var snapshots = survivor.Services.GetRequiredService<BattleSnapshotReadRepository>();
        var botsAfter = await WaitAsync(
            () => snapshots.FindAsync(onlyBots, Cancellation), snapshot => snapshot is not null, WakeUpLimit);
        Assert.NotNull(botsAfter);
        Assert.NotNull(botsAfter.WinnerId);
        Assert.True(botsAfter.Round >= botsBefore.Round);
    }

    private static async Task<HubConnection> ConnectAsync(WebApplicationFactory<Program> factory)
    {
        var server = factory.Server;
        var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(server.BaseAddress, BattleHub.Route), options =>
            {
                options.Transports = HttpTransportType.LongPolling;
                options.HttpMessageHandlerFactory = _ => server.CreateHandler();
            })
            .Build();
        await connection.StartAsync(Cancellation);

        return connection;
    }

    private static ChannelReader<BattleEventDto> Collect(HubConnection connection)
    {
        var channel = Channel.CreateUnbounded<BattleEventDto>();
        connection.On<BattleEventDto>(BattleHub.RoundResolvedMethod, delta => channel.Writer.TryWrite(delta));

        return channel.Reader;
    }

    private static async Task<BattleEventDto> ReadUntilCompletedAsync(
        ChannelReader<BattleEventDto> deltas,
        TimeSpan limit)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        timeout.CancelAfter(limit);

        while (true)
        {
            var delta = await deltas.ReadAsync(timeout.Token);
            if (delta.Status == BattleStatus.Completed)
            {
                return delta;
            }
        }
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
