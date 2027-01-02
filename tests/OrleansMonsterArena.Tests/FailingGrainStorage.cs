using System.Collections.Concurrent;
using Orleans;
using Orleans.Runtime;
using Orleans.Storage;

namespace OrleansMonsterArena.Tests;

/// <summary>
/// Grain storage that works like the one it wraps until a test asks
/// for a failure. Every request for a failure is good for one call.
/// </summary>
/// <param name="inner">The storage that does the work.</param>
internal sealed class FailingGrainStorage(IGrainStorage inner) : IGrainStorage
{
    private readonly ConcurrentDictionary<(string Operation, string StateName), int> _failNext = new();

    /// <summary>
    /// Whether every failure asked for has happened.
    /// </summary>
    public bool HasFailed => _failNext.IsEmpty;

    /// <summary>
    /// Lets the next read of a state fail before anything is loaded,
    /// optionally after skipping <paramref name="skip"/> calls first.
    /// </summary>
    /// <param name="stateName">The name of the persistent state.</param>
    /// <param name="skip">Number of calls to let through before failing.</param>
    public void FailNextRead(string stateName, int skip = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        _failNext[(nameof(ReadStateAsync), stateName)] = skip;
    }

    /// <summary>
    /// Lets the next write of a state fail before anything is stored,
    /// optionally after skipping <paramref name="skip"/> calls first.
    /// </summary>
    /// <param name="stateName">The name of the persistent state.</param>
    /// <param name="skip">Number of calls to let through before failing.</param>
    public void FailNextWrite(string stateName, int skip = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        _failNext[(nameof(WriteStateAsync), stateName)] = skip;
    }

    /// <summary>
    /// Lets the next clear of a state fail before anything is deleted,
    /// optionally after skipping <paramref name="skip"/> calls first.
    /// </summary>
    /// <param name="stateName">The name of the persistent state.</param>
    /// <param name="skip">Number of calls to let through before failing.</param>
    public void FailNextClear(string stateName, int skip = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        _failNext[(nameof(ClearStateAsync), stateName)] = skip;
    }

    /// <summary>
    /// Clears any unconsumed faults so a failing test cannot leak into
    /// subsequent tests sharing the fixture.
    /// </summary>
    public void Reset() => _failNext.Clear();

    /// <inheritdoc />
    public Task ReadStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState) =>
        IsToFail(nameof(ReadStateAsync), stateName)
            ? Task.FromException(new IOException($"The read of '{stateName}' failed."))
            : inner.ReadStateAsync(stateName, grainId, grainState);

    /// <inheritdoc />
    public Task WriteStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState) =>
        IsToFail(nameof(WriteStateAsync), stateName)
            ? Task.FromException(new IOException($"The write of '{stateName}' failed."))
            : inner.WriteStateAsync(stateName, grainId, grainState);

    /// <inheritdoc />
    public Task ClearStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState) =>
        IsToFail(nameof(ClearStateAsync), stateName)
            ? Task.FromException(new IOException($"The clear of '{stateName}' failed."))
            : inner.ClearStateAsync(stateName, grainId, grainState);

    private bool IsToFail(string operation, string stateName)
    {
        var key = (operation, stateName);
        while (_failNext.TryGetValue(key, out var remaining))
        {
            if (remaining == 0)
            {
                if (_failNext.TryRemove(new KeyValuePair<(string, string), int>(key, 0)))
                {
                    return true;
                }
            }
            else if (_failNext.TryUpdate(key, remaining - 1, remaining))
            {
                return false;
            }
        }

        return false;
    }
}
