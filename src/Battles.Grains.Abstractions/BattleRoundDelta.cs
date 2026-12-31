using System.Collections.Immutable;

namespace Battles.Grains.Abstractions;

/// <summary>
/// The round delta a battle grain pushes to its observers after a
/// round is stored (ADR-0014): what happened in the round and where
/// the battle stands afterwards.
/// </summary>
/// <param name="BattleId">The battle's id.</param>
/// <param name="Round">The round that resolved.</param>
/// <param name="Status">The lifecycle state afterwards.</param>
/// <param name="WinnerId">The winner once completed; <see langword="null"/> while running or when abandoned.</param>
/// <param name="TurnDeadline">The deadline of the next round while humans are still fighting.</param>
/// <param name="Events">What happened in the round, in resolution order.</param>
/// <param name="Combatants">Every monster slot as it stands after the round.</param>
[GenerateSerializer]
[Alias("battles.BattleRoundDelta")]
public sealed record BattleRoundDelta(
    [property: Id(0)] Guid BattleId,
    [property: Id(1)] int Round,
    [property: Id(2)] BattleStatus Status,
    [property: Id(3)] string? WinnerId,
    [property: Id(4)] DateTimeOffset? TurnDeadline,
    [property: Id(5)] ImmutableArray<RoundEventSnapshot> Events,
    [property: Id(6)] ImmutableArray<CombatantSnapshot> Combatants);
