namespace OpenTaan.Tests.GameServer;

/// <summary>A clock stopped at one moment, so a test can say what time a packet carries.</summary>
/// <remarks>Its time zone is the one a test names, or UTC, so that no test depends on the machine's.</remarks>
internal sealed class FixedTime(DateTimeOffset now, TimeZoneInfo? zone = null) : TimeProvider
{
    public override TimeZoneInfo LocalTimeZone => zone ?? TimeZoneInfo.Utc;

    public override DateTimeOffset GetUtcNow() => now;
}
