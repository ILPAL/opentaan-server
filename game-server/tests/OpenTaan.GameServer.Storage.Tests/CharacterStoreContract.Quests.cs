using OpenTaan.GameServer;
using OpenTaan.GameServer.Inventories;
using OpenTaan.GameServer.Matches;
using OpenTaan.GameServer.Quests;
using OpenTaan.GameServer.Rooms;
using OpenTaan.Tests.GameServer;

namespace OpenTaan.Tests.Storage;

public abstract partial class CharacterStoreContract
{
    protected const uint OnceQuest = 61;
    protected const uint DailyQuest = 71;
    private const uint LevelQuest = 62;

    private static readonly DateTimeOffset GivenAt = new(2026, 3, 10, 12, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset NextDay = new(2026, 3, 11, 0, 0, 0, TimeSpan.Zero);

    protected static ClientClock QuestClock { get; } = new(new FixedTime(DateTimeOffset.UnixEpoch));

    protected static QuestCatalog QuestsOffered { get; } = new(
    [
        new QuestDefinition(DailyQuest, "Daily", "Each day.") { Daily = true, Rewards = [new GoldReward(1)] },
        new QuestDefinition(OnceQuest, "Once", "One time.") { Goals = [new KillGoal(9), new PlayMatchesGoal(9)], Rewards = [new GoldReward(1)] },
        new QuestDefinition(LevelQuest, "Later", "From level 2.") { MinimumLevel = 2, Goals = [new KillGoal(1)], Rewards = [new GoldReward(1)] },
    ],
    ItemTable.None,
    new RoomOptions());

    [Fact]
    public async Task TheQuestsDueToACharacterAreKeptForItAlone()
    {
        var store = await NewStoreAsync();
        var (kimi, rong) = await TwoCharactersAsync(store);

        var given = await GiveAsync(store, kimi, GivenAt);

        Assert.Equal(1, given!.Level);
        Assert.Equal([StoredQuest.Given(OnceQuest, GivenAt), StoredQuest.Given(DailyQuest, GivenAt)], given.Quests);

        // Asking again later the same day gives nothing new and changes nothing.
        var reopened = await ReopenAsync(store);
        Assert.Equal(given.Quests, (await GiveAsync(reopened, kimi, GivenAt.AddHours(1)))!.Quests);
        Assert.Equal([GivenAt.AddHours(2)], (await GiveAsync(reopened, rong, GivenAt.AddHours(2)))!.Quests.Select(quest => quest.TakenAt).Distinct());
        Assert.Null(await GiveAsync(reopened, rong + 1, GivenAt));
    }

    [Fact]
    public async Task ALevelReachedGivesItsQuests()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);
        await GiveAsync(store, kimi, GivenAt);
        await store.KeepMatchAsync(
            new MatchRecord(Guid.NewGuid(), 1, 11, 3, null, 1, GivenAt, GivenAt, [new MatchPayment(kimi, 0, MatchEnding.Played, true, ExperienceCeiling, 0)]), Cancel);

        var given = await GiveAsync(store, kimi, GivenAt.AddHours(1));

        Assert.Equal(2, given!.Level);
        Assert.Equal([OnceQuest, LevelQuest, DailyQuest], given.Quests.Select(quest => quest.QuestId));
        Assert.Equal(GivenAt.AddHours(1), given.Quests[1].TakenAt);
    }

    [Fact]
    public async Task ManyLobbyEntriesAtOnceGiveEachQuestOnce()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);

        var given = await Race(async contender => await GiveAsync(store, kimi, GivenAt.AddSeconds(contender)));

        // Whoever was first gave them, and everyone else found them.
        var kept = (await GiveAsync(await ReopenAsync(store), kimi, GivenAt.AddHours(2)))!.Quests;
        Assert.Equal(2, kept.Count);
        Assert.All(given, seen => Assert.Equal(kept, seen!.Quests));
        Assert.Equal(kept, Assert.Single(given, seen => seen!.Given.Count > 0)!.Given.OrderBy(quest => quest.QuestId));
    }

    [Fact]
    public async Task AQuestDroppedIsKeptAsDroppedAndGivenAnewTheNextDay()
    {
        var store = await NewStoreAsync();
        var (kimi, rong) = await TwoCharactersAsync(store);
        await GiveAsync(store, kimi, GivenAt);
        await GiveAsync(store, rong, GivenAt);

        Assert.True(await DropAsync(store, kimi, OnceQuest, GivenAt.AddHours(1)));
        Assert.False(await DropAsync(store, kimi, OnceQuest, GivenAt.AddHours(1)));

        var reopened = await ReopenAsync(store);
        var dropped = StoredQuest.Given(OnceQuest, GivenAt) with { State = QuestState.Dropped, EndedAt = GivenAt.AddHours(1) };
        Assert.Equal([dropped, StoredQuest.Given(DailyQuest, GivenAt)], (await GiveAsync(reopened, kimi, NextDay.AddSeconds(-1)))!.Quests);
        Assert.Equal([StoredQuest.Given(OnceQuest, NextDay), StoredQuest.Given(DailyQuest, GivenAt)], (await GiveAsync(reopened, kimi, NextDay))!.Quests);
        Assert.Equal(StoredQuest.Given(OnceQuest, GivenAt), (await GiveAsync(reopened, rong, NextDay))!.Quests[0]);
    }

    [Fact]
    public async Task ADropTheRulesDoNotAllowChangesNothing()
    {
        var store = await NewStoreAsync();
        var (kimi, rong) = await TwoCharactersAsync(store);
        var given = await GiveAsync(store, kimi, GivenAt);

        // A daily quest of today, one it was not given, one there is not, and characters without it.
        Assert.False(await DropAsync(store, kimi, DailyQuest, NextDay.AddSeconds(-1)));
        Assert.False(await DropAsync(store, kimi, LevelQuest, NextDay));
        Assert.False(await DropAsync(store, kimi, 999, NextDay));
        Assert.False(await DropAsync(store, rong, OnceQuest, NextDay));
        Assert.False(await DropAsync(store, rong + 1, OnceQuest, NextDay));

        Assert.Equal(given!.Quests, (await GiveAsync(await ReopenAsync(store), kimi, NextDay))!.Quests);
        Assert.True(await DropAsync(store, kimi, DailyQuest, NextDay));
    }

    [Fact]
    public async Task AQuestTakenOutOfTheFileIsKept()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);
        var given = await GiveAsync(store, kimi, GivenAt);
        var fewer = new QuestCatalog([QuestsOffered.Find(DailyQuest)!], ItemTable.None, new RoomOptions());

        Assert.Equal(given!.Quests, (await ((IQuestStore)store).GiveDueAsync(kimi, fewer, QuestClock, NextDay, Cancel))!.Quests);
        Assert.False(await ((IQuestStore)store).DropAsync(kimi, OnceQuest, fewer, QuestClock, NextDay, Cancel));
    }

    [Fact]
    public async Task ACharactersQuestsGoWithIt()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);
        await GiveAsync(store, kimi, GivenAt);

        Assert.True(await store.DeleteAsync(1001, kimi, Cancel));

        Assert.Null(await GiveAsync(store, kimi, GivenAt));
        Assert.False(await DropAsync(store, kimi, OnceQuest, GivenAt));
    }

    protected static async Task<CharacterQuests?> GiveAsync(object store, uint characterId, DateTimeOffset now) =>
        await ((IQuestStore)store).GiveDueAsync(characterId, QuestsOffered, QuestClock, now, Cancel);

    protected static async Task<bool> DropAsync(object store, uint characterId, uint questId, DateTimeOffset now) =>
        await ((IQuestStore)store).DropAsync(characterId, questId, QuestsOffered, QuestClock, now, Cancel);
}
