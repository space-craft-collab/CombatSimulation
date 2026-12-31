namespace Battles.Grains.Abstractions;

/// <summary>
/// How an ability's element stood against its target's in a round
/// event (ADR-0014).
/// </summary>
public enum AttackEffectiveness
{
    /// <summary>
    /// The target's element beat the attack's.
    /// </summary>
    Weak = 0,

    /// <summary>
    /// Neither element had an advantage.
    /// </summary>
    Normal = 1,

    /// <summary>
    /// The attack's element beat the target's.
    /// </summary>
    Strong = 2,
}
