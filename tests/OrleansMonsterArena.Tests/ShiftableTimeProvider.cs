namespace OrleansMonsterArena.Tests;

/// <summary>
/// A <see cref="TimeProvider"/> that follows real UTC time plus a
/// test-controlled offset, so tests can push deadlines into the past
/// without affecting timers.
/// </summary>
internal sealed class ShiftableTimeProvider : TimeProvider
{
    private long _offsetTicks;

    /// <inheritdoc />
    public override DateTimeOffset GetUtcNow() =>
        DateTimeOffset.UtcNow.AddTicks(Volatile.Read(ref _offsetTicks));

    /// <summary>
    /// Moves the clock forward by <paramref name="delta"/>.
    /// </summary>
    /// <param name="delta">How far to advance the clock.</param>
    public void Advance(TimeSpan delta) => Interlocked.Add(ref _offsetTicks, delta.Ticks);

    /// <summary>
    /// Resets the clock back to real UTC time.
    /// </summary>
    public void Reset() => Volatile.Write(ref _offsetTicks, 0);
}
