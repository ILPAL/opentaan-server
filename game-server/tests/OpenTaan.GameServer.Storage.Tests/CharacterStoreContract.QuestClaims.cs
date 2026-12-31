using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Inventories;
using OpenTaan.GameServer.Matches;
using OpenTaan.GameServer.Quests;
using OpenTaan.GameServer.Rooms;

namespace OpenTaan.Tests.Storage;

public abstract partial class CharacterStoreContract
{
    protected const uint PaidQuest = 63;
    private const uint NextQuest = 64;
    private const uint HigherQuest = 65;
    private const uint LevelTwoQuest = 66;
    private const uint DailyPaidQuest = 72;

    private static readonly DateTimeOffset ClaimedAt = GivenAt.AddHours(1);

    protected static QuestCatalog ClaimsOffered { get; } = new(
    [
        // The two a claim opens, not in the order of their ids.
        new QuestDefinition(HigherQuest, "Higher", "From level 2.") { MinimumLevel = 2, Goals = [new KillGoal(1)], Rewards = [new GoldReward(1)] },
        new QuestDefinition(NextQuest, "Next", "After the first.") { After = PaidQuest, Goals = [new KillGoal(4)], Rewards = [new GoldReward(1)] },
        new QuestDefinition(PaidQuest, "Paid", "Done at once.") { Goals = [new ReachLevelGoal(1)], Rewards = [new ExperienceReward(150), new GoldReward(40)] },
        new QuestDefinition(LevelTwoQuest, "Level", "Reach level 2.") { Goals = [new ReachLevelGoal(2)], Rewards = [new GoldReward(50)] },
        new QuestDefinition(DailyPaidQuest, "Daily", "Each day.") { Daily = true, Rewards = [new GoldReward(3)] },
    ],
    ItemTable.None,
    new RoomOptions());

    [Fact]
    public async Task AClaimPaysKeepsTheQuestClaimedAndGivesWhatItOpens()
    {
        var store = await NewStoreAsync();
        var (kimi, rong) = await TwoCharactersAsync(store);
        await OfferAsync(store, kimi);
        await OfferAsync(store, rong);
        var before = CharacterProgress.Of((await store.FindByIdAsync(kimi, Cancel))!.Info);

        var claim = await ClaimAsync(store, kimi, PaidQuest, doubled: true, grants: [Grant(520_001), Grant(530_001, 6)]);

        Assert.Equal((QuestClaimOutcome.Claimed, 1), (claim.Outcome, claim.LevelBefore));
        Assert.Equal(before with { Level = 2, Experience = before.Experience + 300, Gold = before.Gold + 80 }, claim.Progress);
        Assert.Equal([InventoryKind.Items], claim.Changed);
        Assert.Equal([(520_001u, 1), (530_001u, 6)], claim.Items.Select(item => (item.Details.ItemId, (int)item.Details.Quantity)));
        StoredQuest[] opened = [StoredQuest.Given(HigherQuest, ClaimedAt), StoredQuest.Given(NextQuest, ClaimedAt)];
        Assert.Equal(2, claim.Quests!.Level);
        Assert.Equal(opened, claim.Quests.Given);
        var claimed = StoredQuest.Given(PaidQuest, GivenAt) with { State = QuestState.Claimed, EndedAt = ClaimedAt };
        StoredQuest[] all = [claimed, opened[1], opened[0], StoredQuest.Given(LevelTwoQuest, GivenAt), StoredQuest.Given(DailyPaidQuest, GivenAt)];
        Assert.Equal(all, claim.Quests.Quests);

        var reopened = await ReopenAsync(store);
        Assert.Equal(claim.Progress, CharacterProgress.Of((await reopened.FindByIdAsync(kimi, Cancel))!.Info));
        Assert.Equal(claim.Items, await ((IInventoryStore)reopened).ReadItemsAsync(kimi, Cancel));
        var later = await OfferAsync(reopened, kimi, ClaimedAt);
        Assert.Equal(all, later.Quests);
        Assert.Empty(later.Given);
        Assert.Equal(before, CharacterProgress.Of((await reopened.FindByIdAsync(rong, Cancel))!.Info));
        Assert.Equal(3, (await OfferAsync(reopened, rong, ClaimedAt)).Quests.Count(quest => quest.State == QuestState.Active));
    }

    [Fact]
    public async Task AClaimThatCannotStandChangesNothing()
    {
        var store = await NewStoreAsync();
        var (kimi, rong) = await TwoCharactersAsync(store);
        await OfferAsync(store, kimi);
        await ((IInventoryStore)store).GrantAsync(kimi,
            [.. Enumerable.Range(0, InventoryCapacity.Of(InventoryKind.Items) - 1).Select(index => Grant((uint)(530_100 + index)))], GrantedAt, Cancel);
        Assert.True(await ((IQuestStore)store).DropAsync(kimi, DailyPaidQuest, ClaimsOffered, QuestClock, NextDay, Cancel));
        var before = (await store.FindByIdAsync(kimi, Cancel))!.Info;
        var items = await ((IInventoryStore)store).ReadItemsAsync(kimi, Cancel);
        var quests = (await OfferAsync(store, kimi, NextDay)).Quests;

        Assert.Equal(QuestClaimOutcome.NotDone, (await ClaimAsync(store, kimi, LevelTwoQuest)).Outcome);
        Assert.Equal(QuestClaimOutcome.InventoryFull, (await ClaimAsync(store, kimi, PaidQuest, grants: [Grant(520_001), Grant(520_002)])).Outcome);
        Assert.Equal(QuestClaimOutcome.NoSuchQuest, (await ClaimAsync(store, kimi, NextQuest)).Outcome);
        Assert.Equal(QuestClaimOutcome.NoSuchQuest, (await ClaimAsync(store, kimi, DailyPaidQuest, NextDay)).Outcome);
        Assert.Equal(QuestClaimOutcome.NoSuchQuest, (await ClaimAsync(store, rong, PaidQuest)).Outcome);
        Assert.Equal(QuestClaimOutcome.NoSuchQuest, (await ClaimAsync(store, rong + 1, PaidQuest)).Outcome);

        var reopened = await ReopenAsync(store);
        Assert.Equal(before, (await reopened.FindByIdAsync(kimi, Cancel))!.Info);
        Assert.Equal(items, await ((IInventoryStore)reopened).ReadItemsAsync(kimi, Cancel));
        Assert.Equal(quests, (await OfferAsync(reopened, kimi, NextDay)).Quests);

        // It is still there to claim.
        Assert.Equal(QuestClaimOutcome.Claimed, (await ClaimAsync(reopened, kimi, PaidQuest)).Outcome);
    }

    [Fact]
    public async Task ALevelIsReachedByTheLevelTheCharacterIsKeptAt()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);
        await OfferAsync(store, kimi);
        await store.KeepMatchAsync(
            new MatchRecord(Guid.NewGuid(), 1, 11, 3, null, 1, GivenAt, GivenAt, [new MatchPayment(kimi, 0, MatchEnding.Played, true, ExperienceCeiling, 0)]), Cancel);

        var claim = await ClaimAsync(store, kimi, LevelTwoQuest);

        Assert.Equal((QuestClaimOutcome.Claimed, 2), (claim.Outcome, claim.LevelBefore));
        Assert.Empty(claim.Changed);
    }

    [Fact]
    public async Task OfManySimultaneousClaimsOfOneQuestOnlyOneIsPaid()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);
        await OfferAsync(store, kimi);
        var before = (await store.FindByIdAsync(kimi, Cancel))!.Info.Gold;

        var outcomes = await Race(async _ => (await ClaimAsync(store, kimi, PaidQuest)).Outcome);

        Assert.Single(outcomes, QuestClaimOutcome.Claimed);
        Assert.All(outcomes.Where(outcome => outcome != QuestClaimOutcome.Claimed), outcome => Assert.Equal(QuestClaimOutcome.NoSuchQuest, outcome));
        Assert.Equal(before + 40, (await store.FindByIdAsync(kimi, Cancel))!.Info.Gold);
    }

    [Fact]
    public async Task ADailyQuestIsClaimedOnceForEachDayItIsGiven()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);
        await OfferAsync(store, kimi);
        var before = (await store.FindByIdAsync(kimi, Cancel))!.Info.Gold;

        // Today's gives no other before midnight; one left until the next day gives that day's at once.
        Assert.Empty((await ClaimAsync(store, kimi, DailyPaidQuest)).Quests!.Given);
        Assert.Equal(QuestClaimOutcome.NoSuchQuest, (await ClaimAsync(store, kimi, DailyPaidQuest)).Outcome);
        Assert.Equal([StoredQuest.Given(DailyPaidQuest, NextDay)], (await OfferAsync(store, kimi, NextDay)).Given);
        var third = NextDay.AddDays(1);
        Assert.Equal([StoredQuest.Given(DailyPaidQuest, third)], (await ClaimAsync(store, kimi, DailyPaidQuest, third)).Quests!.Given);

        Assert.Equal(before + 6, (await store.FindByIdAsync(kimi, Cancel))!.Info.Gold);
    }

    [Fact]
    public void ARefusalIsNeverAClaim()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => QuestClaim.Refused(QuestClaimOutcome.Claimed));
    }

    protected static async Task<CharacterQuests> OfferAsync(object store, uint characterId, DateTimeOffset? now = null) =>
        (await ((IQuestStore)store).GiveDueAsync(characterId, ClaimsOffered, QuestClock, now ?? GivenAt, Cancel))!;

    protected static async Task<QuestClaim> ClaimAsync(
        object store, uint characterId, uint questId, DateTimeOffset? now = null, bool doubled = false, params ItemGrant[] grants)
    {
        var quest = ClaimsOffered.Find(questId)!;
        return await ((IQuestStore)store).ClaimAsync(
            characterId, new QuestReceipt(quest, quest.Rewards, doubled, grants), ClaimsOffered, QuestClock, now ?? ClaimedAt, Cancel);
    }
}
