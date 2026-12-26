using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using Shared.Infrastructure.Persistence;

namespace OrleansMonsterArena.Tests;

/// <summary>
/// A second <c>AppHost</c> in a process of its own, so that a test
/// can crash it. A host inside the test process cannot crash: even
/// when Orleans is told to stop at once, the silo still signs off
/// from the cluster.
/// </summary>
internal sealed class AppHostProcess : IAsyncDisposable
{
    /// <summary>
    /// The silo port; the test hosts themselves use the default 11111.
    /// </summary>
    public const int SiloPort = 11112;

    private readonly ConcurrentQueue<string> _output = new();

    private readonly Process _process;

    /// <summary>
    /// Starts the host. It joins the cluster of every other host on
    /// the same Table Storage.
    /// </summary>
    /// <param name="sql">The cold-path SQL Server connection string.</param>
    /// <param name="tableStorage">The Table Storage connection string.</param>
    /// <param name="turnDeadline">The human turn deadline.</param>
    /// <param name="botRoundInterval">The pause between two rounds of
    /// a battle with only bots left.</param>
    public AppHostProcess(string sql, string tableStorage, TimeSpan turnDeadline, TimeSpan botRoundInterval)
    {
        var start = new ProcessStartInfo("dotnet", [Path.Combine(AppContext.BaseDirectory, "AppHost.dll")])
        {
            WorkingDirectory = AppContext.BaseDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            Environment =
            {
                ["ASPNETCORE_ENVIRONMENT"] = "Development",
                ["ASPNETCORE_URLS"] = "http://127.0.0.1:0",
                [$"ConnectionStrings__{ModuleDatabaseExtensions.ConnectionName}"] = sql,
                [$"ConnectionStrings__{SiloStorageExtensions.TableStorageConnectionName}"] = tableStorage,
                ["Orleans__Endpoints__SiloPort"] = SiloPort.ToString(CultureInfo.InvariantCulture),
                ["Battles__Timing__TurnDeadline"] = turnDeadline.ToString(),
                ["Battles__Timing__BotRoundInterval"] = botRoundInterval.ToString(),
            },
        };

        _process = new Process { StartInfo = start };
        _process.OutputDataReceived += (_, line) => Keep(line.Data);
        _process.ErrorDataReceived += (_, line) => Keep(line.Data);
        _process.Start();
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();
    }

    /// <summary>
    /// Whether the process has ended.
    /// </summary>
    public bool HasExited => _process.HasExited;

    /// <summary>
    /// What the host has written to the console so far.
    /// </summary>
    public string Output => string.Join(Environment.NewLine, _output);

    /// <summary>
    /// Ends the process on the spot (SIGKILL on Linux): nothing is
    /// stored, handed over or signed off any more.
    /// </summary>
    /// <returns>A task that completes once the process is gone.</returns>
    public async Task CrashAsync()
    {
        if (!_process.HasExited)
        {
            _process.Kill(entireProcessTree: true);
        }

        await _process.WaitForExitAsync(CancellationToken.None);
    }

    /// <summary>
    /// Makes sure no host outlives its test.
    /// </summary>
    /// <returns>A task that completes once the process is gone.</returns>
    public async ValueTask DisposeAsync()
    {
        await CrashAsync();
        _process.Dispose();
    }

    private void Keep(string? line)
    {
        if (line is not null)
        {
            _output.Enqueue(line);
        }
    }
}
