using Battles.Grains.Abstractions;

namespace Battles.Features.GetBattle;

/// <summary>
/// One monster slot as the HTTP API shows it.
/// </summary>
/// <param name="Slot">The slot, numbered across the whole battle.</param>
/// <param name="ParticipantId">The side fielding the monster.</param>
/// <param name="IsBot">Whether that side is a bot.</param>
/// <param name="SpeciesId">The Catalog species.</param>
/// <param name="HitPoints">Remaining hit points.</param>
/// <param name="MaxHitPoints">Hit points at full health.</param>
/// <param name="Abilities">The monster's abilities in their order, each with its cooldown; empty once the
/// battle is over.</param>
/// <param name="Effects">The effects on the monster; empty once the battle is over.</param>
internal sealed record CombatantResponse(
    int Slot,
    string ParticipantId,
    bool IsBot,
    string SpeciesId,
    int HitPoints,
    int MaxHitPoints,
    IReadOnlyList<AbilityCooldownResponse> Abilities,
    IReadOnlyList<EffectResponse> Effects)
{
    /// <summary>
    /// Maps a grain combatant snapshot to its API representation.
    /// </summary>
    public static CombatantResponse From(CombatantSnapshot combatant) =>
        new(
            combatant.Slot,
            combatant.ParticipantId,
            combatant.IsBot,
            combatant.SpeciesId,
            combatant.HitPoints,
            combatant.MaxHitPoints,
            [.. combatant.Abilities.Select(ability =>
                new AbilityCooldownResponse(ability.AbilityId, ability.RoundsLeft))],
            [.. combatant.Effects.Select(effect =>
                new EffectResponse(effect.Kind, effect.Value, effect.RoundsLeft))]);
}
