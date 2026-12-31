namespace Battles.Grains.Abstractions;

/// <summary>
/// One thing that happened during a resolved round, serialized across
/// silos for battle observers (ADR-0014).
/// </summary>
/// <param name="Kind">Whether an ability was used or a burn ticked.</param>
/// <param name="ActorSlot">The slot of the monster that acted, or the burning monster itself.</param>
/// <param name="TargetSlot">The slot of the target monster.</param>
/// <param name="AbilityId">The ability that was used; <see langword="null"/> for a burn.</param>
/// <param name="Damage">The hit points the target lost.</param>
/// <param name="Healing">The hit points the target regained.</param>
/// <param name="TargetHitPoints">The target's hit points afterwards.</param>
/// <param name="Effectiveness">How the ability's element stood against the target's.</param>
/// <param name="Effect">The effect that came into play.</param>
[GenerateSerializer]
[Alias("battles.RoundEventSnapshot")]
public sealed record RoundEventSnapshot(
    [property: Id(0)] RoundEventType Kind,
    [property: Id(1)] int ActorSlot,
    [property: Id(2)] int TargetSlot,
    [property: Id(3)] string? AbilityId,
    [property: Id(4)] int Damage,
    [property: Id(5)] int Healing,
    [property: Id(6)] int TargetHitPoints,
    [property: Id(7)] AttackEffectiveness Effectiveness,
    [property: Id(8)] RoundEffect Effect);
