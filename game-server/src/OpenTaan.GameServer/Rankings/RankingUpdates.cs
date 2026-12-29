using Microsoft.Extensions.Options;

namespace OpenTaan.GameServer.Rankings;

/// <summary>Ranks every character again each time <see cref="RankingOptions.UpdateEvery"/> has passed.</summary>
/// <remarks>
/// A server that starts asks at once for the update that was due last. The store makes it only
/// if nobody has, so a ranking that was never made, or that missed an update while no server
/// ran, is made then, and a server that only started again changes nothing.
/// </remarks>
/// <param name="rankings">Where the ranking is kept.</param>
/// <param name="options">How often it is updated.</param>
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

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var due = LastDue(time.GetUtcNow());
            var next = await TryUpdateAsync(due, stoppingToken).ConfigureAwait(false)
                ? due + options.Value.UpdateEvery
                : time.GetUtcNow() + RetryDelay;

            // An update can take past the time the next one is due.
            var wait = next - time.GetUtcNow();
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait, time, stoppingToken).ConfigureAwait(false);
            }
        }
    }

    // The last time an update was due, now at the latest: as long ago as the host's clock is
    // past a whole number of intervals since midnight.
    private DateTimeOffset LastDue(DateTimeOffset now)
    {
        var sinceMidnight = TimeZoneInfo.ConvertTime(now, time.LocalTimeZone).TimeOfDay;
        return now - TimeSpan.FromTicks(sinceMidnight.Ticks % options.Value.UpdateEvery.Ticks);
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
