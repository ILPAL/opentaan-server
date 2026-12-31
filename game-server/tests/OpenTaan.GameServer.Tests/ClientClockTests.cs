using OpenTaan.GameServer;
using OpenTaan.Protocol;

namespace OpenTaan.Tests.GameServer;

public sealed class ClientClockTests
{
    // A zone ahead of UTC, so that a time shown in UTC by mistake shows.
    private static readonly TimeZoneInfo Hanoi = TimeZoneInfo.CreateCustomTimeZone("Test +07:00", TimeSpan.FromHours(7), "Test +07:00", "Test +07:00");

    [Fact]
    public void TheTimeNowIsShownOnTheHostsClockToTheStepAtOrBeforeIt()
    {
        var clock = new ClientClock(new FixedTime(new DateTimeOffset(2026, 12, 22, 10, 15, 31, 999, TimeSpan.Zero), Hanoi));

        Assert.Equal(Shown(2026, 12, 22, 17, 15, 28), clock.Now);
    }

    [Fact]
    public void AMomentIsShownOnTheDayTheHostsClockHadThen()
    {
        var clock = new ClientClock(new FixedTime(DateTimeOffset.UnixEpoch, Hanoi));

        Assert.Equal(Shown(2026, 12, 23, 6, 59, 56), clock.At(new DateTimeOffset(2026, 12, 22, 23, 59, 59, TimeSpan.Zero)));
        Assert.Equal(Shown(2026, 12, 23, 7, 0, 0), clock.At(new DateTimeOffset(2026, 12, 23, 0, 0, 3, 999, TimeSpan.Zero)));
    }

    [Theory]
    [InlineData(29, 0, 32)]
    [InlineData(31, 999, 32)]
    [InlineData(32, 0, 32)]
    [InlineData(32, 1, 36)]
    public void AnExpiryIsShownOnTheHostsClockToTheStepAtOrAfterIt(int second, int millisecond, int shownSecond)
    {
        var clock = new ClientClock(new FixedTime(DateTimeOffset.UnixEpoch, Hanoi));

        var shown = clock.ExpiryOf(new DateTimeOffset(2026, 12, 22, 10, 15, second, millisecond, TimeSpan.Zero));

        Assert.Equal(Shown(2026, 12, 22, 17, 15, shownSecond), shown);
    }

    [Fact]
    public void AnExpiryInTheLastStepOfADayIsShownAtTheStartOfTheNext()
    {
        var clock = new ClientClock(new FixedTime(DateTimeOffset.UnixEpoch, Hanoi));

        Assert.Equal(Shown(2026, 12, 23, 0, 0, 0), clock.ExpiryOf(new DateTimeOffset(2026, 12, 22, 16, 59, 57, TimeSpan.Zero)));
    }

    [Fact]
    public void ATimeShownIsTheMomentTheHostsClockShowsIt()
    {
        var clock = new ClientClock(new FixedTime(DateTimeOffset.UnixEpoch, Hanoi));

        Assert.Equal(new DateTimeOffset(2026, 12, 22, 10, 15, 32, TimeSpan.Zero), clock.InstantOf(new DateTime(2026, 12, 22, 17, 15, 32)));
    }

    [Fact]
    public void ADayIsTheHostsCalendarDay()
    {
        var clock = new ClientClock(new FixedTime(DateTimeOffset.UnixEpoch, Hanoi));

        Assert.Equal(new DateOnly(2026, 12, 22), clock.DayOf(new DateTimeOffset(2026, 12, 22, 16, 59, 59, TimeSpan.Zero)));
        Assert.Equal(new DateOnly(2026, 12, 23), clock.DayOf(new DateTimeOffset(2026, 12, 22, 17, 0, 0, TimeSpan.Zero)));
    }

    [Fact]
    public void AnItemThatNeverExpiresIsShownNever()
    {
        var clock = new ClientClock(new FixedTime(DateTimeOffset.UnixEpoch, Hanoi));

        Assert.Equal(GameDateTime.Never, clock.ExpiryOf(null));
    }

    [Theory]
    [InlineData(-4_001)]
    [InlineData(-1)]
    public void TheClientNeverFindsAnItemExpiredBeforeItsExpiry(int millisecondsBefore)
    {
        var expiry = new DateTimeOffset(2026, 12, 22, 10, 15, 30, TimeSpan.Zero);
        var clock = new ClientClock(new FixedTime(expiry.AddMilliseconds(millisecondsBefore), Hanoi));

        // The client finds an item expired once its expiry is before the time it counts.
        Assert.False(clock.ExpiryOf(expiry) < clock.Now);
    }

    private static GameDateTime Shown(int year, int month, int day, int hour, int minute, int second) =>
        GameDateTime.FromDateTime(new DateTime(year, month, day, hour, minute, second, DateTimeKind.Unspecified));
}
