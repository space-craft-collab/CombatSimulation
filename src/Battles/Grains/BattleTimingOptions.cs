namespace Battles.Grains;

/// <summary>
/// Pacing of the round loop (ADR-0007), bound from the
/// <c>Battles:Timing</c> configuration section.
/// </summary>
internal sealed class BattleTimingOptions
{
    /// <summary>
    /// The configuration section the options bind from.
    /// </summary>
    public const string SectionName = "Battles:Timing";

    /// <summary>
    /// How long human sides get to act before the round resolves
    /// without them.
    /// </summary>
    public TimeSpan TurnDeadline { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// How long an open battle waits for an opponent before it is
    /// abandoned.
    /// </summary>
    public TimeSpan JoinDeadline { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The pause between two rounds of a battle with only bots left.
    /// </summary>
    public TimeSpan BotRoundInterval { get; set; } = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// How often each silo's battle relay renews its grain-observer
    /// subscriptions (ADR-0014). Also caps how long watchers wait
    /// to catch up after a battle's silo crashed.
    /// </summary>
    public TimeSpan ObserverRenewalInterval { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How long a battle grain keeps an unrenewed observer in memory
    /// before expiring it (ADR-0014). Must be a multiple of
    /// <see cref="ObserverRenewalInterval"/> so one missed renewal
    /// does not drop the observer.
    /// </summary>
    public TimeSpan ObserverExpiry { get; set; } = TimeSpan.FromSeconds(45);
}
