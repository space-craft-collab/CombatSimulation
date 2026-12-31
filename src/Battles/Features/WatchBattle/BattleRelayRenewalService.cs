using System.Diagnostics.CodeAnalysis;
using Battles.Grains;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Battles.Features.WatchBattle;

/// <summary>
/// Periodically renews the silo's <see cref="BattleRelay"/> observer
/// subscriptions so they stay alive and recover after a battle silo
/// crashes (ADR-0014).
/// </summary>
/// <param name="relay">The silo's battle relay.</param>
/// <param name="timing">Provides the renewal interval.</param>
/// <param name="clock">Clock driving the periodic timer.</param>
/// <param name="logger">Logs unexpected sweep errors.</param>
internal sealed class BattleRelayRenewalService(
    BattleRelay relay,
    IOptions<BattleTimingOptions> timing,
    TimeProvider clock,
    ILogger<BattleRelayRenewalService> logger)
    : BackgroundService
{
    /// <inheritdoc />
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "The renewal loop must stay alive across transient failures.")]
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(timing.Value.ObserverRenewalInterval, clock);

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await relay.RenewAllAsync(stoppingToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    Log.RenewalSweepFailed(logger, exception);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Host is shutting down.
        }
    }
}
