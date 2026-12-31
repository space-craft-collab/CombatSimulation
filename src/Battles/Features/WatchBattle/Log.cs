using Microsoft.Extensions.Logging;

namespace Battles.Features.WatchBattle;

/// <summary>
/// Source-generated log messages of the SignalR battle relay.
/// </summary>
internal static partial class Log
{
    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Renewing observer subscription for battle {BattleId} failed; will retry on the next tick")]
    public static partial void RenewalFailed(ILogger logger, Exception exception, Guid battleId);

    [LoggerMessage(
        Level = LogLevel.Debug,
        Message = "Unsubscribing observer from battle {BattleId} failed; the grain will expire it")]
    public static partial void UnsubscribeFailed(ILogger logger, Exception exception, Guid battleId);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "A battle relay renewal sweep failed unexpectedly")]
    public static partial void RenewalSweepFailed(ILogger logger, Exception exception);
}
