using System.Globalization;
using OpenTaan.GameServer.Rankings;

namespace OpenTaan.Tests.GameServer;

/// <summary>When updates of the ranking are due by the host's clock, also on the days it is changed.</summary>
public sealed class RankingTimesTests
{
    private static readonly TimeSpan Day = TimeSpan.FromDays(1);

    /// <summary>
    /// Hours ahead of UTC, and by the clock when it goes an hour forward on 29 March and an hour
    /// back on 25 October. The third zone does both at the very time the ranking is updated.
    /// </summary>
    public static TheoryData<int, int, int> ChangingZones => new() { { 1, 2, 3 }, { -5, 2, 2 }, { 2, 3, 4 }, { -4, 0, 1 } };

    [Theory]
    [InlineData("1.00:00:00", "03:00", "15 12:34", "15 03:00", "16 03:00")]
    [InlineData("1.00:00:00", "03:00", "15 02:59", "14 03:00", "15 03:00")]
    [InlineData("1.00:00:00", "03:00", "15 03:00", "15 03:00", "16 03:00")]
    [InlineData("1.00:00:00", "00:00", "15 00:00", "15 00:00", "16 00:00")]
    [InlineData("1.00:00:00", "23:45", "15 23:44", "14 23:45", "15 23:45")]
    [InlineData("01:00:00", "03:00", "15 12:34", "15 12:00", "15 13:00")]
    [InlineData("01:00:00", "03:20", "15 00:19", "14 23:20", "15 00:20")]
    [InlineData("06:00:00", "15:00", "15 02:30", "14 21:00", "15 03:00")]
    [InlineData("06:00:00", "15:00", "15 21:30", "15 21:00", "16 03:00")]
    [InlineData("00:01:00", "03:00", "15 12:34", "15 12:34", "15 12:35")]
    public void UpdatesAreDueAtTheirTimesByTheHostsClock(string every, string at, string now, string last, string next)
    {
        foreach (var hours in new[] { 0, 7, -5, 5.5, 14, -12 })
        {
            var zone = TimeZoneInfo.CreateCustomTimeZone($"Host{hours}", TimeSpan.FromHours(hours), null, null);
            DateTimeOffset Shown(string clock) =>
                new(DateTime.ParseExact($"2026-01-{clock}", "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), zone.BaseUtcOffset);

            Assert.Equal((Shown(last), Shown(next)), RankingTimes.Around(Shown(now), Options(every, at), zone));
        }
    }

    [Theory]
    [MemberData(nameof(ChangingZones))]
    public void EveryDayHasOneUpdateAtThreeHoweverTheClocksChange(int hours, int forward, int back)
    {
        var zone = Changing(hours, forward, back);
        var due = RankingTimes.Around(new DateTimeOffset(2026, 1, 1, 12, 0, 0, zone.BaseUtcOffset), Options("1.00:00:00", "03:00"), zone).Last;

        for (var date = new DateTime(2026, 1, 1); date.Year == 2026; date = date.AddDays(1))
        {
            // Where the clocks go from 3 to 4 that day has no 3 in the morning.
            var isLeftOut = forward == 3 && date is { Month: 3, Day: 29 };
            Assert.Equal(date.AddHours(isLeftOut ? 4 : 3), TimeZoneInfo.ConvertTime(due, zone).DateTime);
            due = AssertNothingIsDueBefore(due, "1.00:00:00", zone);
        }
    }

    [Fact]
    public void ATimeTheClocksShowTwiceIsDueOnceTheFirstTime()
    {
        // At 01:00 UTC the clocks go from 4 back to 3.
        var zone = Changing(2, 3, 4);
        var threeAgain = new DateTimeOffset(2026, 10, 25, 1, 0, 0, TimeSpan.Zero);
        Assert.Equal(3, TimeZoneInfo.ConvertTime(threeAgain, zone).Hour);
        Assert.Equal(3, TimeZoneInfo.ConvertTime(threeAgain.AddHours(-1), zone).Hour);

        var around = RankingTimes.Around(threeAgain, Options("1.00:00:00", "03:00"), zone);

        Assert.Equal((threeAgain.AddHours(-1), threeAgain.AddDays(1)), around);
    }

    [Theory]
    [MemberData(nameof(ChangingZones))]
    public void UpdatesAnHourApartOrLessStayAsFarApartAsTheClocksChange(int hours, int forward, int back)
    {
        var zone = Changing(hours, forward, back);
        foreach (var every in new[] { "01:00:00", "00:30:00", "00:20:00" })
        {
            foreach (var changing in new[] { new DateTime(2026, 3, 29), new DateTime(2026, 10, 25) })
            {
                var due = RankingTimes.Around(new DateTimeOffset(changing, zone.GetUtcOffset(changing)), Options(every, "03:00"), zone).Last;
                for (var end = due.AddDays(2); due < end;)
                {
                    var next = AssertNothingIsDueBefore(due, every, zone);
                    Assert.Equal(TimeSpan.Parse(every, CultureInfo.InvariantCulture), next - due);
                    due = next;
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(ChangingZones))]
    public void UpdatesFurtherApartKeepToTheClockAsItChanges(int hours, int forward, int back)
    {
        var zone = Changing(hours, forward, back);
        foreach (var every in new[] { "02:00:00", "03:00:00", "06:00:00", "12:00:00" })
        {
            var interval = TimeSpan.Parse(every, CultureInfo.InvariantCulture);
            foreach (var changing in new[] { new DateTime(2026, 3, 29), new DateTime(2026, 10, 25) })
            {
                var dues = new List<DateTime>();
                var due = RankingTimes.Around(new DateTimeOffset(changing.AddDays(-1), zone.GetUtcOffset(changing.AddDays(-1))), Options(every, "03:00"), zone).Next;
                for (var shown = TimeZoneInfo.ConvertTime(due, zone).DateTime; shown < changing.AddDays(2); shown = TimeZoneInfo.ConvertTime(due, zone).DateTime)
                {
                    dues.Add(shown);
                    due = AssertNothingIsDueBefore(due, every, zone);
                }

                // Each day has as many as any other. The one that is left out comes an hour later.
                Assert.Equal(dues.Count, dues.Distinct().Count());
                Assert.All(dues.GroupBy(shown => shown.Date).Where(day => day.Key >= changing), day => Assert.Equal(Day / interval, day.Count()));
                Assert.All(dues, shown => Assert.True(
                    (shown - shown.Date - TimeSpan.FromHours(3)).Ticks % interval.Ticks == 0
                    || (changing.Month == 3 && shown == changing.AddHours(forward + 1))));
            }
        }
    }

    // Whenever a server starts between two updates it finds the same two. Gives the later one.
    private static DateTimeOffset AssertNothingIsDueBefore(DateTimeOffset due, string every, TimeZoneInfo zone)
    {
        var options = Options(every, "03:00");
        var around = RankingTimes.Around(due, options, zone);
        Assert.Equal(due, around.Last);
        Assert.True(around.Next > due);
        Assert.Equal(around, RankingTimes.Around(due + ((around.Next - due) / 2), options, zone));
        Assert.Equal(around, RankingTimes.Around(around.Next.AddTicks(-1), options, zone));
        return around.Next;
    }

    private static RankingOptions Options(string every, string at) => new()
    {
        UpdateEvery = TimeSpan.Parse(every, CultureInfo.InvariantCulture),
        UpdateAt = TimeOnly.Parse(at, CultureInfo.InvariantCulture),
    };

    private static TimeZoneInfo Changing(int hours, int forward, int back) =>
        TimeZoneInfo.CreateCustomTimeZone($"Changing{hours}", TimeSpan.FromHours(hours), null, null, null,
            [TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new DateTime(2025, 1, 1), new DateTime(2027, 12, 31), TimeSpan.FromHours(1),
                TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, forward, 0, 0), 3, 29),
                TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, back, 0, 0), 10, 25))]);
}
