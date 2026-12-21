using OpenTaan.Protocol;

namespace OpenTaan.Tests.Protocol;

/// <summary>The client's packed date and time: days in the low half, four-second steps in the high half.</summary>
public sealed class GameDateTimeTests
{
    [Fact]
    public void TheFirstDayAtMidnightIsZeroAndEachHalfCountsItsOwnUnit()
    {
        Assert.Equal(0u, GameDateTime.FromDateTime(new DateTime(1900, 1, 1)).Packed);
        Assert.Equal(0x0001_0001u, GameDateTime.FromDateTime(new DateTime(1900, 1, 2, 0, 0, 4)).Packed);
    }

    [Fact]
    public void ATimeIsItsDayFrom1900ThenItsStepsFromMidnightDroppingSecondsBetweenSteps()
    {
        // 46,375 days after 1 January 1900; 13:45:10 is 49,510 seconds, 12,377 steps and two seconds over.
        var time = GameDateTime.FromDateTime(new DateTime(2026, 12, 21, 13, 45, 10));

        Assert.Equal((ushort)46_375, time.Day);
        Assert.Equal((ushort)12_377, time.Step);
        Assert.Equal((12_377u << 16) | 46_375u, time.Packed);
        Assert.Equal(new DateTime(2026, 12, 21, 13, 45, 8), time.ToDateTime());
        Assert.Equal("2026-12-21 13:45:08", time.ToString());
    }

    [Fact]
    public void TimesOrderByDayFirstThenByTimeOfDayWhateverTheirPackedValues()
    {
        var earlierDayLaterHour = GameDateTime.FromDateTime(new DateTime(1900, 1, 2, 23, 0, 0));
        var laterDayAtMidnight = GameDateTime.FromDateTime(new DateTime(1900, 1, 3));

        Assert.True(earlierDayLaterHour.Packed > laterDayAtMidnight.Packed);
        Assert.True(earlierDayLaterHour < laterDayAtMidnight);
        Assert.True(laterDayAtMidnight > earlierDayLaterHour);
        var sameAsEarlier = GameDateTime.FromDateTime(new DateTime(1900, 1, 2, 23, 0, 0));
        Assert.True(earlierDayLaterHour <= sameAsEarlier);
        Assert.True(earlierDayLaterHour >= sameAsEarlier);
        Assert.False(earlierDayLaterHour < sameAsEarlier);
        Assert.Equal(-1, earlierDayLaterHour.CompareTo(laterDayAtMidnight));
        Assert.Equal(0, earlierDayLaterHour.CompareTo(sameAsEarlier));
    }

    [Fact]
    public void NeverIsEveryBitSetAndLaterThanTheLastStepOfTheLastDay()
    {
        var lastStep = GameDateTime.FromDateTime(new DateTime(1900, 1, 1).AddDays(ushort.MaxValue).AddSeconds((24 * 60 * 60) - 1));

        Assert.Equal(uint.MaxValue, GameDateTime.Never.Packed);
        Assert.True(GameDateTime.Never.IsNever);
        Assert.False(lastStep.IsNever);
        Assert.True(GameDateTime.Never > lastStep);
        Assert.Equal("never", GameDateTime.Never.ToString());
        Assert.Throws<InvalidOperationException>(() => GameDateTime.Never.ToDateTime());
    }

    [Fact]
    public void OnlyNeverMayHaveATimeOfDayPastTheEndOfItsDay()
    {
        const uint firstStepPastTheDay = 21_600;

        Assert.Throws<ArgumentOutOfRangeException>(() => new GameDateTime(firstStepPastTheDay << 16));
        Assert.Throws<ArgumentOutOfRangeException>(() => new GameDateTime((uint.MaxValue << 16) | 0xFFFE));
        Assert.Equal(((firstStepPastTheDay - 1) << 16) | 0xFFFF, new GameDateTime(((firstStepPastTheDay - 1) << 16) | 0xFFFF).Packed);
        Assert.Equal(GameDateTime.Never, new GameDateTime(uint.MaxValue));
    }

    [Fact]
    public void ADayBefore1900OrPastWhatSixteenBitsCountIsRefused()
    {
        var firstDay = new DateTime(1900, 1, 1);

        Assert.Throws<ArgumentOutOfRangeException>(() => GameDateTime.FromDateTime(firstDay.AddTicks(-1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => GameDateTime.FromDateTime(firstDay.AddDays(ushort.MaxValue + 1)));
        Assert.Equal(ushort.MaxValue, GameDateTime.FromDateTime(firstDay.AddDays(ushort.MaxValue)).Day);
    }

    [Fact]
    public void TheKindOfADateTimeIsNotLookedAt()
    {
        var shown = new DateTime(2026, 12, 21, 8, 0, 0);

        Assert.Equal(GameDateTime.FromDateTime(shown), GameDateTime.FromDateTime(DateTime.SpecifyKind(shown, DateTimeKind.Utc)));
        Assert.Equal(GameDateTime.FromDateTime(shown), GameDateTime.FromDateTime(DateTime.SpecifyKind(shown, DateTimeKind.Local)));
    }

    [Fact]
    public void TimesAreEqualExactlyWhenTheirPackedValuesAre()
    {
        var time = new GameDateTime(0x1234_5678);

        Assert.Equal(time, new GameDateTime(0x1234_5678));
        Assert.True(time == new GameDateTime(0x1234_5678));
        Assert.True(time != new GameDateTime(0x1234_5679));
        Assert.Equal(time.GetHashCode(), new GameDateTime(0x1234_5678).GetHashCode());
        Assert.False(time.Equals((object)0x1234_5678u));
    }
}
