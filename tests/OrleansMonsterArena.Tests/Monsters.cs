using Battles.Domain;
using Catalog.Contracts;

namespace OrleansMonsterArena.Tests;

/// <summary>
/// Builds fighters with made-up numbers for the unit tests of the
/// combat rules, so those tests do not move when the Catalog seed is
/// retuned.
/// </summary>
internal static class Monsters
{
    /// <summary>
    /// A fighter with round numbers: 40 hit points (also its full
    /// health unless given), attack 10, defense 0 (so a basic attack
    /// deals exactly the attack), speed 10, neutral, knowing only the
    /// basic attack.
    /// </summary>
    /// <param name="slot">The fighter's slot index in the battle.</param>
    /// <param name="participantId">The owning participant id.</param>
    /// <param name="hitPoints">Current hit points.</param>
    /// <param name="attack">Attack stat.</param>
    /// <param name="defense">Defense stat.</param>
    /// <param name="speed">Speed stat determining turn order.</param>
    /// <param name="element">The fighter's element.</param>
    /// <param name="maxHitPoints">Full health; defaults to <paramref name="hitPoints"/>.</param>
    /// <param name="abilities">Extra abilities beyond the basic strike.</param>
    /// <returns>A fresh fighter configured with the given stats.</returns>
    public static Fighter Create(
        int slot,
        string participantId,
        int hitPoints = 40,
        int attack = 10,
        int defense = 0,
        int speed = 10,
        Element element = Element.Neutral,
        int? maxHitPoints = null,
        params AbilitySpec[] abilities) =>
        new()
        {
            Slot = slot,
            ParticipantId = participantId,
            Element = element,
            Attack = attack,
            Defense = defense,
            Speed = speed,
            MaxHitPoints = maxHitPoints ?? hitPoints,
            HitPoints = hitPoints,
            Abilities = [new FighterAbility(AbilitySpec.Strike), .. abilities.Select(spec => new FighterAbility(spec))],
        };

    /// <summary>
    /// The basic attack of one monster on another.
    /// </summary>
    /// <param name="participantId">The acting participant id.</param>
    /// <param name="actorSlot">The slot of the attacking monster.</param>
    /// <param name="targetSlot">The slot of the targeted monster.</param>
    /// <returns>A basic strike action for the round.</returns>
    public static RoundAction Strike(string participantId, int actorSlot, int targetSlot) =>
        new(participantId, actorSlot, targetSlot, AbilitySpec.StrikeId);

    /// <summary>
    /// The fighter with one of its abilities on cooldown.
    /// </summary>
    /// <param name="fighter">The fighter to copy.</param>
    /// <param name="abilityId">The ability to put on cooldown.</param>
    /// <param name="roundsLeft">Remaining cooldown rounds.</param>
    /// <returns>A copy of the fighter with the updated cooldown.</returns>
    public static Fighter WithCooldown(this Fighter fighter, string abilityId, int roundsLeft) =>
        fighter with
        {
            Abilities =
            [
                .. fighter.Abilities.Select(ability =>
                    ability.Spec.Id == abilityId ? ability with { CooldownLeft = roundsLeft } : ability),
            ],
        };
}
