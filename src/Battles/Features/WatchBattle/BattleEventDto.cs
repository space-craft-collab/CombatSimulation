using System.Text.Json.Serialization;
using Battles.Domain;
using Battles.Features.GetBattle;
using Battles.Grains.Abstractions;
using Catalog.Contracts;

namespace Battles.Features.WatchBattle;

/// <summary>
/// The round delta pushed to watching clients (ADR-0007): what
/// happened in the round that just resolved and where the battle
/// stands afterwards. A battle abandoned at the deadline, or a
/// catch-up sent after a silo crash (ADR-0014), sends a delta
/// without events.
/// </summary>
/// <param name="BattleId">The battle's id.</param>
/// <param name="Round">The round that resolved.</param>
/// <param name="Status">The lifecycle state afterwards.</param>
/// <param name="WinnerId">The winner once completed; <see langword="null"/> while running or when abandoned.</param>
/// <param name="TurnDeadline">The deadline of the next round, while humans are still fighting.</param>
/// <param name="Events">What happened, in resolution order.</param>
/// <param name="Combatants">Every monster slot as it stands after the round: hit points, cooldowns and
/// effects. A client shows the events and takes its state from here.</param>
internal sealed record BattleEventDto(
    Guid BattleId,
    int Round,
    [property: JsonConverter(typeof(JsonStringEnumConverter<BattleStatus>))] BattleStatus Status,
    string? WinnerId,
    DateTimeOffset? TurnDeadline,
    IReadOnlyList<RoundEventDto> Events,
    IReadOnlyList<CombatantResponse> Combatants)
{
    /// <summary>
    /// Maps a grain observer's round delta onto the hub's message type.
    /// </summary>
    public static BattleEventDto From(BattleRoundDelta delta) =>
        new(
            delta.BattleId,
            delta.Round,
            delta.Status,
            delta.WinnerId,
            delta.TurnDeadline,
            [.. delta.Events.Select(ToRoundEvent)],
            [.. delta.Combatants.Select(CombatantResponse.From)]);

    /// <summary>
    /// Builds a catch-up delta from a battle state read on renewal or
    /// from the cold store (ADR-0014). While in progress, the battle's
    /// <c>Round</c> is the round waiting to be played, so the last
    /// resolved round is <c>Round - 1</c>; once completed, <c>Round</c>
    /// is the final round itself.
    /// </summary>
    public static BattleEventDto CatchUp(BattleResponse battle) =>
        new(
            battle.BattleId,
            battle.Status == BattleStatus.Completed ? battle.Round : Math.Max(0, battle.Round - 1),
            battle.Status,
            battle.WinnerId,
            battle.TurnDeadline,
            [],
            battle.Combatants);

    private static RoundEventDto ToRoundEvent(RoundEventSnapshot roundEvent) =>
        new(
            roundEvent.Kind switch
            {
                RoundEventType.Ability => RoundEventKind.Ability,
                RoundEventType.Burn => RoundEventKind.Burn,
                _ => throw new InvalidOperationException($"Unknown round event type '{roundEvent.Kind}'."),
            },
            roundEvent.ActorSlot,
            roundEvent.TargetSlot,
            roundEvent.AbilityId,
            roundEvent.Damage,
            roundEvent.Healing,
            roundEvent.TargetHitPoints,
            roundEvent.Effectiveness switch
            {
                AttackEffectiveness.Weak => Effectiveness.Weak,
                AttackEffectiveness.Normal => Effectiveness.Normal,
                AttackEffectiveness.Strong => Effectiveness.Strong,
                _ => throw new InvalidOperationException($"Unknown effectiveness '{roundEvent.Effectiveness}'."),
            },
            roundEvent.Effect switch
            {
                RoundEffect.None => AbilityEffect.None,
                RoundEffect.Burn => AbilityEffect.Burn,
                RoundEffect.Guard => AbilityEffect.Guard,
                RoundEffect.Slow => AbilityEffect.Slow,
                RoundEffect.Heal => AbilityEffect.Heal,
                _ => throw new InvalidOperationException($"Unknown round effect '{roundEvent.Effect}'."),
            });
}
