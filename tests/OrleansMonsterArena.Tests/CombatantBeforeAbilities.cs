namespace OrleansMonsterArena.Tests;

/// <summary>
/// The shape a battle's monster slot was stored in before Phase 4.5:
/// the members with the <c>[Id]</c> numbers 0 to 8 and nothing else.
/// <see cref="GrainStateSerializationTests"/> writes it and reads it
/// back as today's <c>Combatant</c>, the way a battle stored then is
/// read now.
/// </summary>
[GenerateSerializer]
internal sealed class CombatantBeforeAbilities
{
    /// <summary>
    /// The monster's slot index in the battle.
    /// </summary>
    [Id(0)]
    public int Slot { get; init; }

    /// <summary>
    /// The owning participant id.
    /// </summary>
    [Id(1)]
    public string ParticipantId { get; init; } = "";

    /// <summary>
    /// The monster's attack stat.
    /// </summary>
    [Id(2)]
    public int Attack { get; init; }

    /// <summary>
    /// The monster's defense stat.
    /// </summary>
    [Id(3)]
    public int Defense { get; init; }

    /// <summary>
    /// The monster's speed stat.
    /// </summary>
    [Id(4)]
    public int Speed { get; init; }

    /// <summary>
    /// Current hit points.
    /// </summary>
    [Id(5)]
    public int HitPoints { get; init; }

    /// <summary>
    /// Whether the monster's side is controlled by a bot.
    /// </summary>
    [Id(6)]
    public bool IsBot { get; init; }

    /// <summary>
    /// The Catalog species id.
    /// </summary>
    [Id(7)]
    public string SpeciesId { get; init; } = "";

    /// <summary>
    /// Maximum hit points.
    /// </summary>
    [Id(8)]
    public int MaxHitPoints { get; init; }
}
