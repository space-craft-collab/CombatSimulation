namespace Battles.Grains.Abstractions;

/// <summary>
/// The effect that came into play during a round event (ADR-0014).
/// </summary>
public enum RoundEffect
{
    /// <summary>
    /// Plain hit with no additional effect.
    /// </summary>
    None = 0,

    /// <summary>
    /// A burn was applied or dealt its end-of-round damage.
    /// </summary>
    Burn = 1,

    /// <summary>
    /// The monster raised its guard to take less damage.
    /// </summary>
    Guard = 2,

    /// <summary>
    /// The target was slowed.
    /// </summary>
    Slow = 3,

    /// <summary>
    /// The monster restored hit points.
    /// </summary>
    Heal = 4,
}
