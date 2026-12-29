using Microsoft.Extensions.Options;

namespace OpenTaan.GameServer.Rankings;

/// <summary>Ranks every character again at the times <see cref="RankingOptions"/> say.</summary>
/// <remarks>
/// A server that starts asks at once for the update that was due last. The store makes it only
/// if nobody has, so a ranking that was never made, or that missed an update while no server
/// ran, is made then, and a server that only started again changes nothing.
/// </remarks>
/// <param name="rankings">Where the ranking is kept.</param>
/// <param name="options">When it is updated.</param>
/// <param name="time">The host's clock.</param>
/// <param name="logger">The log.</param>
public sealed partial class RankingUpdates(
    IRankingStore rankings,
    IOptions<RankingOptions> options,
    TimeProvider time,
    ILogger<RankingUpdates> logger) : BackgroundService
{
    /// <summary>How long after an update that failed it is tried again.</summary>
    internal static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(1);

    /// <summary>
    /// The longest it waits before it looks at the clock again. A wait can stand still while the
    /// computer sleeps, and an update due meanwhile would then be late by as long as it slept.
    /// </summary>
    internal static readonly TimeSpan LongestWait = TimeSpan.FromMinutes(1);

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var (due, next) = RankingTimes.Around(time.GetUtcNow(), options.Value, time.LocalTimeZone);
            if (!await TryUpdateAsync(due, stoppingToken).ConfigureAwait(false))
            {
                next = time.GetUtcNow() + RetryDelay;
            }

            // An update can take past the time the next one is due.
            for (var wait = next - time.GetUtcNow(); wait > TimeSpan.Zero; wait = next - time.GetUtcNow())
            {
                await Task.Delay(wait < LongestWait ? wait : LongestWait, time, stoppingToken).ConfigureAwait(false);
            }
        }
    }

    // Whether the update is made, by this server or another.
    private async Task<bool> TryUpdateAsync(DateTimeOffset due, CancellationToken stoppingToken)
    {
        var started = time.GetTimestamp();
        try
        {
            if (await rankings.UpdateAsync(due, stoppingToken).ConfigureAwait(false))
            {
                LogUpdated(logger, due, (long)time.GetElapsedTime(started).TotalMilliseconds);
            }

            return true;
        }
        catch (Exception exception)
        {
            if (!stoppingToken.IsCancellationRequested)
            {
                LogFailed(logger, exception, due, RetryDelay);
            }

            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "The ranking due at {Due:u} was made in {Elapsed} ms")]
    private static partial void LogUpdated(ILogger logger, DateTimeOffset due, long elapsed);

    [LoggerMessage(Level = LogLevel.Error, Message = "The ranking due at {Due:u} could not be made, and is tried again in {Delay}")]
    private static partial void LogFailed(ILogger logger, Exception exception, DateTimeOffset due, TimeSpan delay);
}
