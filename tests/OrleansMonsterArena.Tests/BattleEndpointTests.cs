using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text;
using Battles.Domain;
using Battles.Features.GetBattle;
using Battles.Features.JoinBattle;
using Battles.Features.ListBattles;
using Battles.Features.StartBattle;
using Battles.Features.SubmitAction;
using Battles.Grains.Abstractions;
using Catalog.Domain;
using Catalog.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace OrleansMonsterArena.Tests;

/// <summary>
/// Plays the Battles feature slices over HTTP: start a battle
/// against the bot, submit turns, read the state back.
/// </summary>
/// <param name="host">The shared booted host.</param>
[Collection(AppHostFixture.CollectionName)]
public sealed class BattleEndpointTests(AppHostFixture host)
{
    // Two monsters a side: one action per side fells at most one
    // monster each, so the first round cannot end the battle.
    private static readonly string[] Pair = ["lava-crab", "moss-golem"];

    private static readonly string[] Crab = ["lava-crab"];

    private static readonly string[] Fox = ["ember-fox"];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private static Uri Actions(Guid battleId) => HttpBattleDriver.Actions(battleId);

    [Fact]
    public async Task PostBattle_ValidTeam_Returns201AndBotFieldsOneMonsterToo()
    {
        // Arrange
        using var client = host.Factory.CreateClient();

        // Act
        using var response = await client.PostAsJsonAsync(
            TestArenas.VolcanoBattles, StartBody("lava-crab"), Cancellation);

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var battle = await response.Content.ReadFromJsonAsync<BattleResponse>(Cancellation);
        Assert.NotNull(battle);
        Assert.Equal(BattleStatus.InProgress, battle.Status);
        Assert.NotNull(battle.TurnDeadline);
        Assert.Equal(Difficulty.Normal, battle.Difficulty);
        Assert.Equal(new Uri($"/battles/{battle.BattleId}", UriKind.Relative), response.Headers.Location);
        Assert.Collection(
            battle.Combatants,
            player => AssertFresh(player, 0, "player-1", false, "lava-crab"),
            bot => AssertFresh(bot, 1, "bot", true, BotPick(0)));
    }

    [Fact]
    public async Task PostBattle_DifficultyEasy_Returns201EasyAndWeakensOnlyTheBotsMonster()
    {
        // Arrange
        using var client = host.Factory.CreateClient();
        var crab = Seeded("lava-crab");
        var botSpecies = Seeded(BotPick(0));

        // Act
        using var response = await client.PostAsJsonAsync(
            TestArenas.VolcanoBattles,
            new { playerId = "player-1", monsterSpeciesIds = Crab, difficulty = "Easy" },
            Cancellation);

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var battle = await response.Content.ReadFromJsonAsync<BattleResponse>(Cancellation);
        Assert.NotNull(battle);
        Assert.Equal(Difficulty.Easy, battle.Difficulty);
        Assert.Equal(crab.MaxHitPoints, battle.Combatants[0].MaxHitPoints);
        var bot = battle.Combatants[1];
        AssertFresh(bot, 1, "bot", true, botSpecies.Id);
        Assert.Equal(EasyHandicap.Scale(botSpecies.MaxHitPoints, EasyHandicap.MaxHitPointsPercent), bot.MaxHitPoints);
    }

    [Fact]
    public async Task GetBattle_EasyBattleCompleted_ShowsEasyFromTheColdStore()
    {
        // Arrange
        using var client = host.Factory.CreateClient();
        var driver = new HttpBattleDriver(client);
        using var started = await client.PostAsJsonAsync(
            TestArenas.VolcanoBattles,
            new { playerId = $"player-{Guid.NewGuid():N}", monsterSpeciesIds = Fox, difficulty = "Easy" },
            Cancellation);
        var battle = await started.Content.ReadFromJsonAsync<BattleResponse>(Cancellation);
        Assert.NotNull(battle);

        // Act
        var final = await driver.PlayToTheEndAsync(battle.BattleId);

        // Assert: the bot's monster keeps its weakened full health.
        Assert.Equal(Difficulty.Easy, final.Difficulty);
        var bot = Assert.Single(final.Combatants, combatant => combatant.IsBot);
        Assert.Equal(
            EasyHandicap.Scale(Seeded(bot.SpeciesId).MaxHitPoints, EasyHandicap.MaxHitPointsPercent),
            bot.MaxHitPoints);
    }

    [Theory]
    [InlineData("\"Hard\"")]
    [InlineData("7")]
    public async Task PostBattle_UnknownDifficulty_Returns400(string difficulty)
    {
        // Arrange
        using var client = host.Factory.CreateClient();
        using var body = new StringContent(
            $$"""{"playerId":"player-1","monsterSpeciesIds":["lava-crab"],"difficulty":{{difficulty}}}""",
            Encoding.UTF8,
            "application/json");

        // Act
        using var response = await client.PostAsync(TestArenas.VolcanoBattles, body, Cancellation);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("\"Boss\"")]
    [InlineData("99")]
    public async Task PostBattle_UnknownOpponent_Returns400(string opponent)
    {
        // Arrange
        using var client = host.Factory.CreateClient();
        using var body = new StringContent(
            $$"""{"playerId":"player-1","monsterSpeciesIds":["lava-crab"],"opponent":{{opponent}}}""",
            Encoding.UTF8,
            "application/json");

        // Act
        using var response = await client.PostAsync(TestArenas.VolcanoBattles, body, Cancellation);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PostBattle_NullMonsterSpeciesIds_Returns400()
    {
        // Arrange
        using var client = host.Factory.CreateClient();
        using var body = new StringContent(
            """{"playerId":"player-1","monsterSpeciesIds":null}""",
            Encoding.UTF8,
            "application/json");

        // Act
        using var response = await client.PostAsync(TestArenas.VolcanoBattles, body, Cancellation);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PostBattle_UnknownSpecies_Returns400()
    {
        // Arrange
        using var client = host.Factory.CreateClient();

        // Act
        using var response = await client.PostAsJsonAsync(
            TestArenas.VolcanoBattles, StartBody("no-such-monster"), Cancellation);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("", "lava-crab")]
    [InlineData("bot", "lava-crab")]
    [InlineData("this-player-id-has-sixty-five-characters-one-more-than-allowed-64", "lava-crab")]
    [InlineData("player-1 ", "lava-crab")]
    [InlineData(" player-1", "lava-crab")]
    [InlineData("player-1", "Lava-Crab")]
    [InlineData("player-1", null)]
    public async Task PostBattle_InvalidRequest_Returns400(string playerId, string? speciesId)
    {
        // Arrange
        using var client = host.Factory.CreateClient();
        string[] team = speciesId is null ? [] : [speciesId];

        // Act
        using var response = await client.PostAsJsonAsync(
            TestArenas.VolcanoBattles, new { playerId, monsterSpeciesIds = team }, Cancellation);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PostBattle_FourMonsters_Returns400()
    {
        // Arrange: one more than a side may field.
        using var client = host.Factory.CreateClient();
        string[] team = ["lava-crab", "lava-crab", "lava-crab", "lava-crab"];

        // Act
        using var response = await client.PostAsJsonAsync(
            TestArenas.VolcanoBattles, new { playerId = "player-1", monsterSpeciesIds = team }, Cancellation);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PostBattle_ThreeMonsters_BotFieldsThreeOfItsOwnInTheFollowingSlots()
    {
        // Arrange
        using var client = host.Factory.CreateClient();
        string[] team = ["ember-fox", "lava-crab", "moss-golem"];

        // Act
        using var response = await client.PostAsJsonAsync(
            TestArenas.VolcanoBattles, new { playerId = "player-1", monsterSpeciesIds = team }, Cancellation);

        // Assert: the player takes slots 0-2 in pick order, the bot
        // slots 3-5 with three different species of its own choice.
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var battle = await response.Content.ReadFromJsonAsync<BattleResponse>(Cancellation);
        Assert.NotNull(battle);
        Assert.Collection(
            battle.Combatants,
            combatant => AssertFresh(combatant, 0, "player-1", false, "ember-fox"),
            combatant => AssertFresh(combatant, 1, "player-1", false, "lava-crab"),
            combatant => AssertFresh(combatant, 2, "player-1", false, "moss-golem"),
            combatant => AssertFresh(combatant, 3, "bot", true, BotPick(0)),
            combatant => AssertFresh(combatant, 4, "bot", true, BotPick(1)),
            combatant => AssertFresh(combatant, 5, "bot", true, BotPick(2)));
    }

    [Fact]
    public async Task PostAction_HumanStrikes_Returns200WithNextRound()
    {
        // Arrange: the player holds slots 0-1, the bot 2-3.
        using var client = host.Factory.CreateClient();
        var battle = await new HttpBattleDriver(client).StartAgainstBotAsync("player-1", Pair);

        // Act
        using var response = await client.PostAsJsonAsync(
            Actions(battle.BattleId), new { participantId = "player-1", actorSlot = 0, targetSlot = 2 }, Cancellation);

        // Assert: the bot acted inline, so the answer already shows
        // the next round.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var next = await response.Content.ReadFromJsonAsync<BattleResponse>(Cancellation);
        Assert.NotNull(next);
        Assert.Equal(BattleStatus.InProgress, next.Status);
        Assert.Equal(2, next.Round);
    }

    [Fact]
    public async Task PostAction_AfterBattleCompleted_Returns409()
    {
        // Arrange: play against the bot until either side has won.
        using var client = host.Factory.CreateClient();
        var driver = new HttpBattleDriver(client);
        var battle = await driver.StartAgainstBotAsync("player-1", "ember-fox");
        await driver.PlayToTheEndAsync(battle.BattleId);

        // Act
        using var response = await client.PostAsJsonAsync(
            Actions(battle.BattleId), new { participantId = "player-1", actorSlot = 0, targetSlot = 1 }, Cancellation);

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var final = await driver.GetAsync(battle.BattleId);
        BattleAssert.Decided(final);
    }

    [Fact]
    public async Task PostAction_TargetingOwnMonster_Returns400()
    {
        // Arrange
        using var client = host.Factory.CreateClient();
        var battle = await new HttpBattleDriver(client).StartAgainstBotAsync("player-1", "lava-crab");

        // Act
        using var response = await client.PostAsJsonAsync(
            Actions(battle.BattleId), new { participantId = "player-1", actorSlot = 0, targetSlot = 0 }, Cancellation);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PostAction_UnknownAbility_Returns400()
    {
        // Arrange
        using var client = host.Factory.CreateClient();
        var battle = await new HttpBattleDriver(client).StartAgainstBotAsync("player-1", "lava-crab");

        // Act
        using var response = await client.PostAsJsonAsync(
            Actions(battle.BattleId),
            new { participantId = "player-1", actorSlot = 0, targetSlot = 1, abilityId = "fireball" },
            Cancellation);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PostAction_UnknownBattle_Returns404()
    {
        // Arrange
        using var client = host.Factory.CreateClient();

        // Act
        using var response = await client.PostAsJsonAsync(
            Actions(Guid.NewGuid()), new { participantId = "player-1", actorSlot = 0, targetSlot = 1 }, Cancellation);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetBattle_UnknownBattle_Returns404()
    {
        // Arrange
        using var client = host.Factory.CreateClient();

        // Act
        using var response = await client.GetAsync(new Uri($"/battles/{Guid.NewGuid()}", UriKind.Relative), Cancellation);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task BattlesServices_CancelledToken_CancelsBeforeCompleting()
    {
        // Arrange
        var unknownBattle = Guid.NewGuid();
        var services = host.Factory.Services;
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            services.GetRequiredService<GetBattleService>().FindAsync(unknownBattle, cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            services.GetRequiredService<ListBattlesService>().ListAsync(TestArenas.Volcano, cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            services.GetRequiredService<StartBattleService>().StartAsync(
                TestArenas.Volcano,
                new StartBattleRequest { PlayerId = "player-1", MonsterSpeciesIds = Crab },
                cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            services.GetRequiredService<JoinBattleService>().JoinAsync(
                unknownBattle,
                new JoinBattleRequest { PlayerId = "player-2", MonsterSpeciesIds = Crab },
                cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            services.GetRequiredService<JoinBattleService>().JoinBotAsync(
                unknownBattle, Difficulty.Normal, cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            services.GetRequiredService<SubmitActionService>().SubmitAsync(
                unknownBattle,
                new SubmitActionRequest { ParticipantId = "player-1", ActorSlot = 0, TargetSlot = 1 },
                cancelled.Token));
    }

    [Fact]
    public void BattlesHttpEndpoints_AllHandlers_AcceptCancellationToken()
    {
        // Arrange
        var endpoints = host.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.Metadata.GetMetadata<MethodInfo>()?.DeclaringType?.Namespace?.StartsWith(
                "Battles.Features.", StringComparison.Ordinal) == true)
            .ToList();

        // Assert
        Assert.NotEmpty(endpoints);
        Assert.All(endpoints, endpoint =>
        {
            var handler = endpoint.Metadata.GetMetadata<MethodInfo>()!;
            Assert.Contains(handler.GetParameters(), parameter => parameter.ParameterType == typeof(CancellationToken));
        });
    }

    private static object StartBody(string speciesId) =>
        new { playerId = "player-1", monsterSpeciesIds = new[] { speciesId } };

    // A monster as a battle fields it: in its slot, for its side, at
    // full health.
    // The bot's team in the test hosts: it draws the first species
    // left each time (AppHostFixture.FirstOfWhatIsLeft), so it fields
    // the species in the order of their names.
    private static string BotPick(int position) =>
        SpeciesSeed.All.OrderBy(seeded => seeded.Name, StringComparer.Ordinal).ElementAt(position).Id;

    private static MonsterSpecies Seeded(string speciesId) =>
        SpeciesSeed.All.Single(seeded => seeded.Id == speciesId);

    private static void AssertFresh(
        CombatantResponse combatant,
        int slot,
        string participantId,
        bool isBot,
        string speciesId)
    {
        Assert.Equal(slot, combatant.Slot);
        Assert.Equal(participantId, combatant.ParticipantId);
        Assert.Equal(isBot, combatant.IsBot);
        Assert.Equal(speciesId, combatant.SpeciesId);
        Assert.True(combatant.MaxHitPoints > 0, $"Expected positive max hit points: {combatant}.");
        Assert.Equal(combatant.MaxHitPoints, combatant.HitPoints);
    }
}
