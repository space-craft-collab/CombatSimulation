namespace Battles.Grains.Abstractions;

/// <summary>
/// What kind of event occurred within a resolved round (ADR-0014).
/// </summary>
public enum RoundEventType
{
    /// <summary>
    /// A monster used an ability.
    /// </summary>
    Ability = 0,

    /// <summary>
    /// A burn dealt damage at the end of the round.
    /// </summary>
    Burn = 1,
}
