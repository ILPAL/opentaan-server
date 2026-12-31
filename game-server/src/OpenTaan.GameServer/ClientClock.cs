using OpenTaan.Protocol;

namespace OpenTaan.GameServer;

/// <summary>Times as the client is shown them: on the host's clock, in the client's 4-second steps.</summary>
/// <remarks>
/// <para>
/// The client takes the time it is sent when it connects, counts on from it, and checks
/// the expiry of every item it holds against that. It asks about the items it finds
/// expired, and the server checks them against its own clock. So it is shown the time
/// to the step at or before it, and every expiry to the step at or after it: an item the
/// client finds expired has expired on the server too.
/// </para>
/// <para>
/// The wire names no time zone, and the client shows the times it is sent as they are,
/// so they are given in the host's own. The server itself compares instants, so a change
/// of clocks, such as the end of summer time, never makes an item expire early; until
/// the client connects again, it is only the times it shows that are off.
/// </para>
/// </remarks>
public sealed class ClientClock(TimeProvider time)
{
    private const long TicksPerStep = GameDateTime.SecondsPerStep * TimeSpan.TicksPerSecond;

    /// <summary>The time now, to the step at or before it.</summary>
    public GameDateTime Now => At(time.GetUtcNow());

    /// <summary>The time at <paramref name="instant"/>, to the step at or before it.</summary>
    public GameDateTime At(DateTimeOffset instant) => GameDateTime.FromDateTime(Local(instant));

    /// <summary>When an item that expires at <paramref name="expiresAt"/> expires, to the step at or after it; never, for null.</summary>
    public GameDateTime ExpiryOf(DateTimeOffset? expiresAt)
    {
        if (expiresAt is not { } instant)
        {
            return GameDateTime.Never;
        }

        // A day holds a whole number of steps, so a step starts wherever the ticks do.
        var local = Local(instant);
        var intoStep = local.Ticks % TicksPerStep;
        return GameDateTime.FromDateTime(intoStep == 0 ? local : local.AddTicks(TicksPerStep - intoStep));
    }

    /// <summary>The moment the client shows as <paramref name="shown"/>, a time with no zone.</summary>
    public DateTimeOffset InstantOf(DateTime shown)
    {
        var local = DateTime.SpecifyKind(shown, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, time.LocalTimeZone.GetUtcOffset(local));
    }

    /// <summary>The day the host's calendar shows at <paramref name="instant"/>.</summary>
    public DateOnly DayOf(DateTimeOffset instant) => DateOnly.FromDateTime(Local(instant));

    private DateTime Local(DateTimeOffset instant) => TimeZoneInfo.ConvertTime(instant, time.LocalTimeZone).DateTime;
}
