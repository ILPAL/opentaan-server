using OpenTaan.GameServer;
using OpenTaan.GameServer.Inventories;
using OpenTaan.GameServer.Matches;
using OpenTaan.GameServer.Quests;
using OpenTaan.GameServer.Rooms;
using OpenTaan.Protocol.Quests;

namespace OpenTaan.Tests.GameServer;

/// <summary>Which quests a character is given and when, which it may drop, and how far it has got with one. Every quest is invented.</summary>
public sealed class QuestRulesTests
{
    private const uint Once = 21;
    private const uint Later = 22;
    private const uint Hard = 23;
    private const uint Daily = 31;

    // Seven hours ahead of UTC, so that a day taken in UTC by mistake shows.
    private static readonly TimeZoneInfo Hanoi = TimeZoneInfo.CreateCustomTimeZone("Test +07:00", TimeSpan.FromHours(7), null, null);

    // Noon on 10 March 2026 there.
    private static readonly DateTimeOffset Noon = new(2026, 3, 10, 5, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset Midnight = new(2026, 3, 10, 17, 0, 0, TimeSpan.Zero);

    private static readonly ClientClock Clock = ClockIn(Hanoi);

    private static readonly QuestCatalog Catalog = new(
    [
        Quest(Daily) with { Daily = true },
        Quest(Later) with { After = Once },
        Quest(Once),
        Quest(Hard) with { MinimumLevel = 6 },
    ],
    ItemTable.None,
    new RoomOptions());

    [Fact]
    public void ANewCharacterIsGivenWhatItsLevelAllowsAndWaitsForNoOtherQuestInTheFilesOrder()
    {
        var given = QuestRules.Due(Catalog, level: 5, [], Clock, Noon);

        Assert.Equal([StoredQuest.Given(Daily, Noon), StoredQuest.Given(Once, Noon)], given);
        Assert.All(given, quest => Assert.Equal((QuestState.Active, null, 0), (quest.State, quest.EndedAt, quest.Counts.Count)));
    }

    [Fact]
    public void AQuestIsGivenFromItsLowestLevelOn()
    {
        Assert.DoesNotContain(Hard, Due(level: 5));
        Assert.Contains(Hard, Due(level: 6));
        Assert.Contains(Hard, Due(level: 7));
    }

    [Theory]
    [InlineData(QuestState.Active, false)]
    [InlineData(QuestState.Dropped, false)]
    [InlineData(QuestState.Claimed, true)]
    public void AQuestThatWaitsForAnotherIsGivenOnceThatOneIsClaimed(QuestState earlier, bool given)
    {
        Assert.Equal(given, Due(5, Had(Once, earlier, taken: Noon)).Contains(Later));
    }

    [Fact]
    public void AQuestACharacterHasIsNotGivenAgainHoweverLongItTakes()
    {
        Assert.Empty(Due(5, Noon.AddDays(40), Had(Once, QuestState.Active, Noon), Had(Daily, QuestState.Active, Noon)));
    }

    [Fact]
    public void AQuestClaimedIsGivenOnceForAllAndADailyOneAgainTheNextDay()
    {
        StoredQuest[] claimed = [Had(Once, QuestState.Claimed, Noon), Had(Later, QuestState.Claimed, Noon), Had(Daily, QuestState.Claimed, Noon)];

        Assert.Empty(Due(5, Midnight.AddTicks(-1), claimed));
        Assert.Equal([Daily], Due(5, Midnight, claimed));
        Assert.Equal([Daily], Due(5, Midnight.AddDays(30), claimed));
    }

    [Fact]
    public void ADailyQuestOfYesterdayClaimedTodayDoesNotCostTodays()
    {
        var claimed = Had(Daily, QuestState.Claimed, taken: Noon) with { EndedAt = Midnight.AddHours(1) };

        Assert.Equal([Daily], Due(5, Midnight.AddHours(1), claimed, Had(Once, QuestState.Active, Noon)));
    }

    [Theory]
    [InlineData(Once)]
    [InlineData(Daily)]
    public void AQuestDroppedIsGivenAgainTheDayAfterItWasDropped(uint questId)
    {
        // Taken days before, so that only the day it was dropped can keep it away.
        var dropped = Had(questId, QuestState.Dropped, taken: Noon.AddDays(-3)) with { EndedAt = Noon };

        Assert.DoesNotContain(questId, Due(5, Midnight.AddTicks(-1), dropped));
        Assert.Contains(questId, Due(5, Midnight, dropped));
    }

    [Fact]
    public void AQuestGivenAgainStartsFromNothing()
    {
        var before = Had(Once, QuestState.Dropped, Noon) with { Counts = new Dictionary<byte, ushort> { [0] = 2 } };

        var again = Assert.Single(QuestRules.Due(Catalog, 5, [before, Had(Daily, QuestState.Active, Noon)], Clock, Midnight));

        Assert.Equal(StoredQuest.Given(Once, Midnight), again);
    }

    [Theory]
    [InlineData(3, 29, 23)]
    [InlineData(10, 25, 25)]
    public void TheDayTheClocksChangeIsOneDay(int month, int day, int hours)
    {
        // The clocks go forward at 2 on 29 March, and back at 3 on 25 October.
        var clock = ClockIn(TimeZoneInfo.CreateCustomTimeZone("Changing", TimeSpan.FromHours(1), null, null, null,
            [TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new DateTime(2025, 1, 1), new DateTime(2027, 12, 31), TimeSpan.FromHours(1),
                TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 29),
                TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 25))]));
        var start = clock.InstantOf(new DateTime(2026, month, day));
        var claimed = Had(Daily, QuestState.Claimed, taken: start);
        var once = Had(Once, QuestState.Active, start);

        Assert.Empty(Ids(QuestRules.Due(Catalog, 5, [claimed, once], clock, start.AddHours(hours).AddTicks(-1))));
        Assert.Equal([Daily], Ids(QuestRules.Due(Catalog, 5, [claimed, once], clock, start.AddHours(hours))));
    }

    [Fact]
    public void AClockSetBackGivesNothingTwice()
    {
        StoredQuest[] owned = [Had(Daily, QuestState.Claimed, Noon), Had(Once, QuestState.Dropped, Noon)];

        Assert.Empty(Due(5, Noon.AddDays(-2), owned));
        Assert.False(QuestRules.MayDrop(Catalog, Had(Daily, QuestState.Active, Noon), Clock, Noon.AddDays(-2)));
    }

    [Fact]
    public void ADailyQuestMayBeDroppedFromTheDayAfterItWasGivenAndAnyOtherAtOnce()
    {
        var daily = Had(Daily, QuestState.Active, Noon);

        Assert.False(QuestRules.MayDrop(Catalog, daily, Clock, Midnight.AddTicks(-1)));
        Assert.True(QuestRules.MayDrop(Catalog, daily, Clock, Midnight));
        Assert.True(QuestRules.MayDrop(Catalog, Had(Once, QuestState.Active, Noon), Clock, Noon));
    }

    [Fact]
    public void OnlyAQuestTheCharacterHasAndTheHostOffersMayBeDropped()
    {
        Assert.False(QuestRules.MayDrop(Catalog, null, Clock, Midnight));
        Assert.False(QuestRules.MayDrop(Catalog, Had(Once, QuestState.Claimed, Noon), Clock, Midnight));
        Assert.False(QuestRules.MayDrop(Catalog, Had(Once, QuestState.Dropped, Noon), Clock, Midnight));
        Assert.False(QuestRules.MayDrop(Catalog, Had(99, QuestState.Active, Noon), Clock, Midnight));
    }

    [Fact]
    public void AGoalIsCountedUpToWhatItAsksForAndALevelIsReachedOrNot()
    {
        Assert.Equal((4, 3, 4), (QuestRules.TargetOf(new KillGoal(4)), QuestRules.CountOf(new KillGoal(4), 3, 1), QuestRules.CountOf(new KillGoal(4), 9, 1)));
        Assert.Equal((50, 12), (QuestRules.TargetOf(new EarnGuildPointsGoal(50)), QuestRules.CountOf(new EarnGuildPointsGoal(50), 12, 1)));

        // What was counted says nothing of a level.
        var level = new ReachLevelGoal(5);
        Assert.Equal((1, 0, 1, 1), (QuestRules.TargetOf(level), QuestRules.CountOf(level, 7, 4), QuestRules.CountOf(level, 0, 5), QuestRules.CountOf(level, 0, 6)));
    }

    [Fact]
    public void AQuestIsDoneOnceEveryGoalIsAndAtOnceWithNone()
    {
        var quest = Quest(Once) with { Goals = [new KillGoal(3), new ReachLevelGoal(5)] };

        Assert.False(QuestRules.IsDone(quest, Counting(0, 3), level: 4));
        Assert.False(QuestRules.IsDone(quest, Counting(0, 2), level: 5));
        Assert.False(QuestRules.IsDone(quest, Counting(1, 3), level: 5));
        Assert.True(QuestRules.IsDone(quest, Counting(0, 3), level: 5));
        Assert.True(QuestRules.IsDone(quest, Counting(0, 9), level: 6));
        Assert.True(QuestRules.IsDone(quest with { Goals = [] }, StoredQuest.Given(Once, Noon), level: 1));
    }

    [Fact]
    public void RewardsArePaidTogetherAndTwiceOverWhenDoubled()
    {
        QuestRewardDefinition[] rewards =
            [new ExperienceReward(100), new GoldReward(30), new LevelExperienceReward(1000), new GoldReward(7), new ItemReward(701, 5)];

        Assert.Equal(new Earning(1_260, 37), QuestRules.PayOf(rewards, doubled: false, level: 5));
        Assert.Equal(new Earning(2_520, 74), QuestRules.PayOf(rewards, doubled: true, level: 5));
        Assert.Equal(new Earning(0, 0), QuestRules.PayOf([new ItemReward(701)], doubled: true, level: 5));
    }

    // What the client prints for each, worked out apart from the server. In double precision
    // 300 at level 3 would be 310, and 1100 at level 68 would be 27540.
    [Theory]
    [InlineData(105, 1, 105)]
    [InlineData(105, 2, 105)]
    [InlineData(100, 3, 100)]
    [InlineData(100, 4, 110)]
    [InlineData(3, 10, 0)]
    [InlineData(300, 3, 320)]
    [InlineData(1000, 5, 1160)]
    [InlineData(240, 30, 940)]
    [InlineData(1100, 68, 27530)]
    [InlineData(1000, 70, 27600)]
    [InlineData(1000, 71, 28980)]
    [InlineData(1000, 72, 28980)]
    [InlineData(1000, 109, 28980)]
    public void ExperienceThatRisesWithTheLevelIsWhatTheClientPrints(uint amount, ushort level, uint expected)
    {
        Assert.Equal(expected, QuestRules.LevelExperienceOf(amount, level));
    }

    private static StoredQuest Counting(byte goal, ushort count) =>
        StoredQuest.Given(Once, Noon) with { Counts = new Dictionary<byte, ushort> { [goal] = count } };

    private static QuestDefinition Quest(uint id) => new(id, $"Quest {id}", "Do it.")
    {
        Goals = [new ShowEmotionGoal(QuestEmotion.Smile, 2, 3)],
        Rewards = [new GoldReward(5)],
    };

    private static StoredQuest Had(uint questId, QuestState state, DateTimeOffset taken) =>
        StoredQuest.Given(questId, taken) with { State = state, EndedAt = state == QuestState.Active ? null : taken };

    private static uint[] Due(ushort level, params StoredQuest[] owned) => Due(level, Noon, owned);

    private static uint[] Due(ushort level, DateTimeOffset now, params StoredQuest[] owned) => Ids(QuestRules.Due(Catalog, level, owned, Clock, now));

    private static uint[] Ids(IEnumerable<StoredQuest> quests) => [.. quests.Select(quest => quest.QuestId)];

    private static ClientClock ClockIn(TimeZoneInfo zone) => new(new FixedTime(DateTimeOffset.UnixEpoch, zone));
}
