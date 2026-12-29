namespace OpenTaan.GameServer.Rankings;

/// <summary>When updates of the ranking are due, by the clock of the host.</summary>
/// <remarks>
/// As the clocks go forward they leave out an hour, and an update due in it comes that much
/// later. As they go back they show an hour twice. An update due in it is due once, the first
/// time, unless updates are no further apart than the clocks went back: every hour still has
/// one then.
/// </remarks>
internal static class RankingTimes
{
    /// <summary>When the last update was due, <paramref name="now"/> at the latest, and when the next one is.</summary>
    public static (DateTimeOffset Last, DateTimeOffset Next) Around(DateTimeOffset now, RankingOptions options, TimeZoneInfo zone)
    {
        var last = DateTimeOffset.MinValue;
        var next = DateTimeOffset.MaxValue;
        var today = TimeZoneInfo.ConvertTime(now, zone).Date;

        // Yesterday had an update, and tomorrow has one, whatever the clocks do today.
        for (var shown = today.AddDays(-1) + options.UpdateAt.ToTimeSpan(); shown < today.AddDays(2); shown += options.UpdateEvery)
        {
            foreach (var due in Showing(shown, options.UpdateEvery, zone))
            {
                if (due > now)
                {
                    next = due < next ? due : next;
                }
                else if (due > last)
                {
                    last = due;
                }
            }
        }

        return (last, next);
    }

    // When the host's clock shows a time that an update is due at.
    private static DateTimeOffset[] Showing(DateTime shown, TimeSpan every, TimeZoneInfo zone)
    {
        if (!zone.IsAmbiguousTime(shown))
        {
            // For a time that is left out this is the offset before the change, which makes it later by as much as was left out.
            return [new(shown, zone.GetUtcOffset(shown))];
        }

        var offsets = zone.GetAmbiguousTimeOffsets(shown);
        var first = new DateTimeOffset(shown, offsets.Max());
        var second = new DateTimeOffset(shown, offsets.Min());
        return second - first >= every ? [first, second] : [first];
    }
}
