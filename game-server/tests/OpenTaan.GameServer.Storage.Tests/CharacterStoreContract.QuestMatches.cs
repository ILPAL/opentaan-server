using Microsoft.Extensions.Options;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Guilds;
using OpenTaan.GameServer.Inventories;
using OpenTaan.GameServer.Matches;
using OpenTaan.GameServer.Quests;
using OpenTaan.GameServer.Rooms;

namespace OpenTaan.Tests.Storage;

public abstract partial class CharacterStoreContract
{
    protected static IOptions<GuildOptions> GuildSettings { get; } = Options.Create(new GuildOptions { MostMembers = 1 });

    protected abstract IGuildStore GuildsOf(ICharacterStore store);

    [Fact]
    public async Task MatchesAddToEachGoalUntilItIsDoneAndOnlyChangedGoalsAreTold()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);
        await GiveAsync(store, kimi, GivenAt);

        var first = (await store.KeepMatchAsync(QuestMatch(Played(kimi, kills: 5)), Cancel))[kimi].Quests!;
        var second = (await store.KeepMatchAsync(QuestMatch(Played(kimi, kills: 6)), Cancel))[kimi].Quests!;
        var third = (await store.KeepMatchAsync(QuestMatch(Played(kimi, kills: 1)), Cancel))[kimi].Quests!;

        Assert.Equal([new GoalChange(OnceQuest, 0, 5), new GoalChange(OnceQuest, 1, 1)], first.Changed);
        Assert.Equal([new GoalChange(OnceQuest, 0, 9), new GoalChange(OnceQuest, 1, 2)], second.Changed);
        Assert.Equal([new GoalChange(OnceQuest, 1, 3)], third.Changed);
        Assert.Equal(5, first.Character.Quests[0].Counts[0]);
        var kept = (await GiveAsync(await ReopenAsync(store), kimi, NextDay))!.Quests;
        Assert.Equal(third.Character.Quests, kept);
        Assert.Equal(new Dictionary<byte, ushort> { [0] = 9, [1] = 3 }, kept[0].Counts);
    }

    [Fact]
    public async Task OfManyKeepingOneMatchAtOnceOnlyTheFirstCountsItAndKnowsWhatChanged()
    {
        var store = await NewStoreAsync();
        var (kimi, rong) = await TwoCharactersAsync(store);
        await GiveAsync(store, kimi, GivenAt);
        await GiveAsync(store, rong, GivenAt);
        var match = QuestMatch(Played(rong, slot: 1), Played(kimi, kills: 2));

        var told = await Race(async _ => await store.KeepMatchAsync(match, Cancel));

        var first = Assert.Single(told, kept => kept[kimi].Quests!.Changed is not null);
        Assert.Equal([new GoalChange(OnceQuest, 0, 2), new GoalChange(OnceQuest, 1, 1)], first[kimi].Quests!.Changed);
        Assert.Equal([new GoalChange(OnceQuest, 1, 1)], first[rong].Quests!.Changed);
        var reopened = await ReopenAsync(store);
        var again = await reopened.KeepMatchAsync(match, Cancel);
        foreach (var id in new[] { kimi, rong })
        {
            var kept = (await GiveAsync(reopened, id, NextDay))!.Quests;
            Assert.Equal(first[id].Quests!.Character.Quests, kept);
            Assert.All(told.Append(again).Where(answer => answer != first), answer =>
            {
                var retry = answer[id].Quests!;
                Assert.Null(retry.Changed);
                Assert.Empty(retry.Character.Given);
                Assert.Equal(kept, retry.Character.Quests);
            });
        }
    }

    [Fact]
    public async Task ANewPaymentCountsEvenWhenTheMatchIsAlreadyKept()
    {
        var store = await NewStoreAsync();
        var (kimi, rong) = await TwoCharactersAsync(store);
        await GiveAsync(store, kimi, GivenAt);
        await GiveAsync(store, rong, GivenAt);
        var match = QuestMatch(Played(kimi));
        await store.KeepMatchAsync(match, Cancel);
        await store.KeepMatchAsync(QuestMatch(Played(kimi, kills: 1)), Cancel);

        var paid = await store.KeepMatchAsync(match with { Payments = [.. match.Payments, Played(rong, slot: 1)] }, Cancel);

        var retry = paid[kimi].Quests!;
        Assert.Null(retry.Changed);
        Assert.Equal(new Dictionary<byte, ushort> { [0] = 1, [1] = 2 }, retry.Character.Quests[0].Counts);
        Assert.Equal([new GoalChange(OnceQuest, 1, 1)], paid[rong].Quests!.Changed);
    }

    [Fact]
    public async Task ALeaverOrAMatchWithoutQuestsChangesNoCounts()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);
        var before = await GiveAsync(store, kimi, GivenAt);
        var left = QuestMatch(new MatchPayment(kimi, 0, MatchEnding.Left, false, 0, 0));
        var withoutDeeds = QuestMatch(Paid(kimi, 0, won: true, 0, 0));
        var none = QuestMatch(Played(kimi)) with { Quests = new QuestBook(QuestCatalog.None, QuestClock) };
        var missing = QuestMatch(Played(kimi)) with { Quests = null };

        Assert.Null((await store.KeepMatchAsync(left, Cancel))[kimi].Quests);
        Assert.Null((await store.KeepMatchAsync(withoutDeeds, Cancel))[kimi].Quests);
        Assert.Null((await store.KeepMatchAsync(none, Cancel))[kimi].Quests);
        Assert.Null((await store.KeepMatchAsync(missing, Cancel))[kimi].Quests);
        Assert.Equal(before!.Quests, (await GiveAsync(await ReopenAsync(store), kimi, NextDay))!.Quests);
    }

    [Fact]
    public async Task AQuestGivenForTheLevelAMatchReachesStartsAfterThatMatch()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);
        await GiveAsync(store, kimi, GivenAt);
        var match = QuestMatch(Played(kimi, kills: 1) with { Experience = ExperienceCeiling });

        var gains = (await store.KeepMatchAsync(match, Cancel))[kimi].Quests!;

        Assert.Equal((1, 2), (gains.LevelBefore, gains.Character.Level));
        Assert.Equal([new GoalChange(OnceQuest, 0, 1), new GoalChange(OnceQuest, 1, 1)], gains.Changed);
        Assert.Equal([StoredQuest.Given(LevelQuest, match.Ended)], gains.Character.Given);
        var later = await GiveAsync(await ReopenAsync(store), kimi, NextDay);
        Assert.Equal(gains.Character.Quests, later!.Quests);
        Assert.Equal(StoredQuest.Given(LevelQuest, match.Ended), later.Quests[1]);
        Assert.Empty(later.Given);
    }

    [Fact]
    public async Task AMatchAcrossMidnightCountsForQuestsAlreadyHeldThenGivesTheNewDaysQuests()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);
        var daily = QuestsOffered.Find(DailyQuest)! with { Goals = [new PlayMatchesGoal(1)] };
        var catalog = new QuestCatalog([QuestsOffered.Find(OnceQuest)!, daily], ItemTable.None, new RoomOptions());
        var book = new QuestBook(catalog, QuestClock);
        await ((IQuestStore)store).GiveDueAsync(kimi, catalog, QuestClock, GivenAt, Cancel);
        await store.KeepMatchAsync(QuestMatch(Played(kimi)) with { Quests = book }, Cancel);
        var claim = await ((IQuestStore)store).ClaimAsync(
            kimi, new QuestReceipt(daily, daily.Rewards, false, []), catalog, QuestClock, GivenAt.AddHours(4), Cancel);
        Assert.Equal(QuestClaimOutcome.Claimed, claim.Outcome);
        var match = QuestMatch(Played(kimi)) with { Started = NextDay.AddMinutes(-5), Ended = NextDay.AddMinutes(1), Quests = book };

        var gains = (await store.KeepMatchAsync(match, Cancel))[kimi].Quests!;

        Assert.Equal([new GoalChange(OnceQuest, 1, 2)], gains.Changed);
        Assert.Equal([StoredQuest.Given(DailyQuest, match.Ended)], gains.Character.Given);
        var later = await ((IQuestStore)await ReopenAsync(store)).GiveDueAsync(kimi, catalog, QuestClock, match.Ended, Cancel);
        Assert.Equal(StoredQuest.Given(DailyQuest, match.Ended), later!.Quests[1]);
        Assert.Empty(later.Given);
    }

    [Fact]
    public async Task AQuestDroppedWithCountsStartsFromNothingTheNextDay()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);
        await GiveAsync(store, kimi, GivenAt);
        var paid = await store.KeepMatchAsync(QuestMatch(Played(kimi, kills: 2)), Cancel);
        Assert.Equal(new Dictionary<byte, ushort> { [0] = 2, [1] = 1 }, paid[kimi].Quests!.Character.Quests[0].Counts);

        Assert.True(await DropAsync(store, kimi, OnceQuest, GivenAt.AddHours(4)));

        var reopened = await ReopenAsync(store);
        Assert.Empty((await GiveAsync(reopened, kimi, NextDay.AddSeconds(-1)))!.Quests[0].Counts);
        var given = await GiveAsync(reopened, kimi, NextDay);
        Assert.Equal(StoredQuest.Given(OnceQuest, NextDay), Assert.Single(given!.Given));
        Assert.Equal(given.Given[0], given.Quests[0]);
    }

    [Fact]
    public async Task AClaimedQuestADroppedOneAndOneNoLongerOfferedGainNothing()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);
        await GiveAsync(store, kimi, GivenAt);
        await OfferAsync(store, kimi);
        Assert.Equal(QuestClaimOutcome.Claimed, (await ClaimAsync(store, kimi, PaidQuest)).Outcome);
        Assert.True(await DropAsync(store, kimi, OnceQuest, ClaimedAt));
        var before = await GiveAsync(store, kimi, ClaimedAt);

        // The host changed what the claimed quest asks for and took its follow-up out of the file.
        var changed = ClaimsOffered.Find(PaidQuest)! with { Goals = [new KillGoal(1)] };
        var catalog = new QuestCatalog([changed, QuestsOffered.Find(OnceQuest)!], ItemTable.None, new RoomOptions());
        var match = QuestMatch(Played(kimi, kills: 2)) with { Quests = new QuestBook(catalog, QuestClock) };
        var gains = (await store.KeepMatchAsync(match, Cancel))[kimi].Quests!;

        Assert.Empty(gains.Changed!);
        Assert.Equal(before!.Quests, gains.Character.Quests);
        Assert.Equal(before.Quests, (await GiveAsync(await ReopenAsync(store), kimi, match.Ended))!.Quests);
    }

    [Fact]
    public async Task OnlyTheCharacterWhoseGuildGetsThePointsCountsThem()
    {
        var store = await NewStoreAsync();
        var (kimi, rong) = await TwoCharactersAsync(store);
        var quest = QuestsOffered.Find(OnceQuest)! with { Goals = [new EarnGuildPointsGoal(20)] };
        var catalog = new QuestCatalog([quest], ItemTable.None, new RoomOptions());
        var quests = (IQuestStore)store;
        await quests.GiveDueAsync(kimi, catalog, QuestClock, GivenAt, Cancel);
        await quests.GiveDueAsync(rong, catalog, QuestClock, GivenAt, Cancel);
        var match = QuestMatch(Played(kimi) with { GuildPoints = 7 }, Played(rong, slot: 1) with { GuildPoints = 7 }) with
        {
            Quests = new QuestBook(catalog, QuestClock),
        };
        var guilds = GuildsOf(store);
        Assert.Equal(GuildOutcome.Done, (await guilds.FoundAsync(kimi, "Team", Cancel)).Outcome);

        var paid = await store.KeepMatchAsync(match, Cancel);

        Assert.Equal([new GoalChange(OnceQuest, 0, 7)], paid[kimi].Quests!.Changed);
        Assert.Empty(paid[rong].Quests!.Changed!);
        Assert.Equal(7u, (await guilds.FindByMemberAsync(kimi, Cancel))!.Points);
        var reopened = (IQuestStore)await ReopenAsync(store);
        Assert.Equal(7, (await reopened.GiveDueAsync(kimi, catalog, QuestClock, NextDay, Cancel))!.Quests[0].Counts[0]);
        Assert.Empty((await reopened.GiveDueAsync(rong, catalog, QuestClock, NextDay, Cancel))!.Quests[0].Counts);
    }

    [Fact]
    public async Task AGoalDoneOnceMoreIsKeptUntilItIsDoneAsOftenAsItAsks()
    {
        var store = await NewStoreAsync();
        var (kimi, rong) = await TwoCharactersAsync(store);
        await GiveAsync(store, kimi, GivenAt);
        await GiveAsync(store, rong, GivenAt);
        await store.KeepMatchAsync(QuestMatch(Played(kimi, kills: 7)), Cancel);

        var gains = await CountAsync(store, kimi, OnceQuest, goal: 0);

        Assert.Equal([new GoalChange(OnceQuest, 0, 8)], gains!.Changed);
        Assert.Equal((1, 1), (gains.LevelBefore, gains.Character.Level));
        Assert.Empty(gains.Character.Given);
        Assert.Equal(new Dictionary<byte, ushort> { [0] = 8, [1] = 1 }, gains.Character.Quests[0].Counts);
        var reopened = await ReopenAsync(store);
        Assert.Equal(gains.Character.Quests, (await GiveAsync(reopened, kimi, NextDay))!.Quests);
        Assert.Equal([new GoalChange(OnceQuest, 0, 9)], (await CountAsync(reopened, kimi, OnceQuest, goal: 0))!.Changed);
        Assert.Null(await CountAsync(reopened, kimi, OnceQuest, goal: 0));
        Assert.Empty((await GiveAsync(reopened, rong, NextDay))!.Quests[0].Counts);
    }

    [Fact]
    public async Task AGoalOfAQuestTheCharacterDoesNotHaveNowIsNotCounted()
    {
        var store = await NewStoreAsync();
        var (kimi, rong) = await TwoCharactersAsync(store);
        await GiveAsync(store, kimi, GivenAt);
        Assert.True(await DropAsync(store, kimi, OnceQuest, GivenAt));
        var before = (await GiveAsync(store, kimi, GivenAt))!.Quests;

        Assert.Null(await CountAsync(store, kimi, OnceQuest, goal: 0));
        Assert.Null(await CountAsync(store, kimi, LevelQuest, goal: 0));
        Assert.Null(await CountAsync(store, kimi, DailyQuest, goal: 0));
        Assert.Null(await CountAsync(store, kimi, 999, goal: 0));
        Assert.Null(await CountAsync(store, rong, OnceQuest, goal: 0));
        Assert.Null(await CountAsync(store, rong + 1, OnceQuest, goal: 0));

        Assert.Equal(before, (await GiveAsync(await ReopenAsync(store), kimi, GivenAt))!.Quests);
    }

    [Fact]
    public async Task ManyCountsAtOnceEachAddOneAndStopAtTheTarget()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);
        await GiveAsync(store, kimi, GivenAt);

        var gains = await Race(async _ => await CountAsync(store, kimi, OnceQuest, goal: 1));

        var counts = gains.OfType<QuestGains>().Select(gain => Assert.Single(gain.Changed!).Count).Order().ToArray();
        Assert.Equal(Enumerable.Range(1, Math.Min(gains.Length, 9)).Select(count => (ushort)count), counts);
        Assert.Equal(counts[^1], (await GiveAsync(await ReopenAsync(store), kimi, GivenAt))!.Quests[0].Counts[1]);
    }

    private static async Task<QuestGains?> CountAsync(object store, uint characterId, uint questId, byte goal) =>
        await ((IQuestStore)store).CountAsync(characterId, questId, goal, QuestsOffered, Cancel);

    private static MatchRecord QuestMatch(params MatchPayment[] payments) => MatchOf(Guid.NewGuid(), payments) with
    {
        MissionDifficulty = 1,
        Started = GivenAt.AddHours(2),
        Ended = GivenAt.AddHours(3),
        Quests = new QuestBook(QuestsOffered, QuestClock),
    };

    private static MatchPayment Played(uint characterId, byte slot = 0, byte kills = 0) => Paid(characterId, slot, won: true, 0, 0) with
    {
        Deeds = new QuestDeeds(Teams: null, Weapon: 1, Kills: kills, BoxesByGhost: 0, BoxesByShot: 0, WithFriend: false),
    };
}
