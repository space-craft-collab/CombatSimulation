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
    private readonly ConcurrentDictionary<(string Operation, string StateName), bool> _failNext = new();

    /// <summary>
    /// Whether every failure asked for has happened.
    /// </summary>
    public bool HasFailed => _failNext.IsEmpty;

    /// <summary>
    /// Lets the next read of a state fail before anything is loaded.
    /// </summary>
    /// <param name="stateName">The name of the persistent state.</param>
    public void FailNextRead(string stateName) => _failNext[(nameof(ReadStateAsync), stateName)] = true;

    /// <summary>
    /// Lets the next write of a state fail before anything is stored.
    /// </summary>
    /// <param name="stateName">The name of the persistent state.</param>
    public void FailNextWrite(string stateName) => _failNext[(nameof(WriteStateAsync), stateName)] = true;

    /// <summary>
    /// Lets the next clear of a state fail before anything is deleted.
    /// </summary>
    /// <param name="stateName">The name of the persistent state.</param>
    public void FailNextClear(string stateName) => _failNext[(nameof(ClearStateAsync), stateName)] = true;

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

    private bool IsToFail(string operation, string stateName) => _failNext.TryRemove((operation, stateName), out _);
}
