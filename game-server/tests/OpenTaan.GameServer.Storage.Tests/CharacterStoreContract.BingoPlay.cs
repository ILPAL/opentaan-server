using OpenTaan.GameServer.Bingo;
using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Inventories;
using OpenTaan.GameServer.Shop;
using OpenTaan.Protocol.Bingo;

namespace OpenTaan.Tests.Storage;

public abstract partial class CharacterStoreContract
{
    private const uint Gem = 500_001;
    private const uint Ring = 510_001;

    // An invented card: a free cell in the middle, a ring in the last, two gems in each of the rest.
    private static readonly BingoCardDefinition PlayedCard = new(
        81,
        GridSize: 3,
        RequiredLines: 1,
        [.. Enumerable.Range(0, 9).Select(position => position switch
        {
            4 => new BingoCellDefinition(4, BingoCellKind.Free, 0, 0, 0),
            8 => new BingoCellDefinition(8, BingoCellKind.Ring, 2, Ring, 1),
            _ => new BingoCellDefinition((byte)position, BingoCellKind.Material, 1, Gem, 2),
        })],
        [GoldReward]);

    [Fact]
    public async Task ACellFilledTakesAllItRequiresFromTheStackAndIsKeptFull()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoBuyersAsync(store);
        var card = await CardOfAsync(store, kimi, GoldReward);
        var owned = await GiveMaterialsAsync(store, kimi, gems: 5);
        var cards = (IBingoStore)store;

        var third = await cards.FillCellAsync(kimi, card.CardId, PlayedCard.Cells[3], Material(owned, Gem), UsedAt, Cancel);
        var first = await cards.FillCellAsync(kimi, card.CardId, PlayedCard.Cells[0], Material(owned, Gem), UsedAt, Cancel);
        var ring = await cards.FillCellAsync(kimi, card.CardId, PlayedCard.Cells[8], Material(owned, Ring), UsedAt, Cancel);

        Assert.Equal(card with { FilledCells = [3] }, third!.Card);
        Assert.Equal([InventoryKind.Bingo], third.Changed);
        Assert.Equal(3, Assert.Single(third.Items, item => item.Details.ItemId == Gem).Details.Quantity);
        Assert.Equal(card with { FilledCells = [0, 3] }, first!.Card);
        Assert.Equal(card with { FilledCells = [0, 3, 8] }, ring!.Card);
        Assert.Equal([InventoryKind.Items], ring.Changed);
        var left = Assert.Single(ring.Items);
        Assert.Equal((Gem, (ushort)1), (left.Details.ItemId, left.Details.Quantity));

        var reopened = await ReopenAsync(store);
        Assert.Equal([ring.Card], await ((IBingoStore)reopened).ReadCardsAsync(kimi, Cancel));
        Assert.Equal(ring.Items, await ((IInventoryStore)reopened).ReadItemsAsync(kimi, Cancel));
    }

    [Fact]
    public async Task ACellIsNotFilledTwiceNorWithTooFewNorWithWhatIsNotTheCharactersAsTheClientNamesIt()
    {
        var store = await NewStoreAsync();
        var (kimi, rong) = await TwoBuyersAsync(store);
        var card = await CardOfAsync(store, kimi, GoldReward);
        var others = await CardOfAsync(store, rong, GoldReward);
        var owned = await GiveMaterialsAsync(store, kimi, gems: 3);
        var gem = Material(owned, Gem);
        var cards = (IBingoStore)store;
        Assert.NotNull(await cards.FillCellAsync(kimi, card.CardId, PlayedCard.Cells[0], gem, UsedAt, Cancel));
        var before = await ((IInventoryStore)store).ReadItemsAsync(kimi, Cancel);

        (uint Character, uint Card, int Cell, BingoMaterial Material)[] refused =
        [
            (kimi, card.CardId, 0, gem),
            (kimi, card.CardId, 1, gem),
            (kimi, card.CardId, 4, gem),
            (kimi, card.CardId, 8, Material(owned, Ring) with { Kind = InventoryKind.Bingo }),
            (kimi, card.CardId, 8, Material(owned, Ring) with { ItemUid = 9_999 }),
            (kimi, card.CardId, 8, Material(owned, Ring) with { ItemId = 510_002 }),
            (kimi, others.CardId, 8, Material(owned, Ring)),
            (rong, others.CardId, 8, Material(owned, Ring)),
            (kimi, 9_999, 8, Material(owned, Ring)),
        ];
        foreach (var (character, cardId, cell, material) in refused)
        {
            Assert.Null(await cards.FillCellAsync(character, cardId, PlayedCard.Cells[cell], material, UsedAt, Cancel));
        }

        Assert.Equal(before, await ((IInventoryStore)store).ReadItemsAsync(kimi, Cancel));
        Assert.Equal([card with { FilledCells = [0] }], await cards.ReadCardsAsync(kimi, Cancel));
        Assert.Equal([others], await cards.ReadCardsAsync(rong, Cancel));
    }

    [Fact]
    public async Task ARingThatHasExpiredFillsNothing()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoBuyersAsync(store);
        var card = await CardOfAsync(store, kimi, GoldReward);
        var owned = (await ((IInventoryStore)store).GrantAsync(kimi, [Grant(Ring, days: 1)], GrantedAt, Cancel)).Items;
        var expiry = GrantedAt.AddDays(1);
        var cards = (IBingoStore)store;

        Assert.Null(await cards.FillCellAsync(kimi, card.CardId, PlayedCard.Cells[8], Material(owned, Ring), expiry, Cancel));
        Assert.NotNull(await cards.FillCellAsync(kimi, card.CardId, PlayedCard.Cells[8], Material(owned, Ring), expiry.AddSeconds(-1), Cancel));
    }

    [Fact]
    public async Task OfManySimultaneousFillsOfOneCellOnlyOneTakesTheMaterial()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoBuyersAsync(store);
        var card = await CardOfAsync(store, kimi, GoldReward);
        var owned = await GiveMaterialsAsync(store, kimi, gems: 200);

        var results = await Race(async _ =>
            await ((IBingoStore)store).FillCellAsync(kimi, card.CardId, PlayedCard.Cells[0], Material(owned, Gem), UsedAt, Cancel));

        Assert.Single(results, result => result is not null);
        Assert.Equal(198, (await ((IInventoryStore)store).ReadItemsAsync(kimi, Cancel)).Single(item => item.Details.ItemId == Gem).Details.Quantity);
    }

    [Fact]
    public async Task ACompletedCardGivesItsItemAndIsGone()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoBuyersAsync(store);
        var reward = new BingoRewardDefinition(BingoRewardKind.Item, 520_001, 1, 1, 0, 0, 0);
        var card = await CompletedCardAsync(store, kimi, reward);
        var other = await CardOfAsync(store, kimi, GoldReward);
        var expiry = new DateTimeOffset(2030, 1, 15, 23, 59, 0, TimeSpan.Zero);

        var claim = await ((IBingoStore)store).ClaimAsync(
            kimi, card.CardId, PlayedCard, [new ItemGrant(520_001, 1, Days: null, WornAs: null, 7, 8, 9, ExpiresAt: expiry)], UsedAt, Cancel);

        Assert.Equal((BingoClaimOutcome.Claimed, null), (claim.Outcome, claim.Progress));
        Assert.Equal([InventoryKind.Items], claim.Changed);
        var given = Assert.Single(claim.Items).Details;
        Assert.Equal(new ItemDetails(520_001, 1, expiry, 7, 8, 9), given);
        var reopened = await ReopenAsync(store);
        Assert.Equal([other], await ((IBingoStore)reopened).ReadCardsAsync(kimi, Cancel));
        Assert.Equal(claim.Items, await ((IInventoryStore)reopened).ReadItemsAsync(kimi, Cancel));
        Assert.Equal(BingoClaimOutcome.NoSuchCard, (await ((IBingoStore)reopened).ClaimAsync(kimi, card.CardId, PlayedCard, [], UsedAt, Cancel)).Outcome);
    }

    [Theory]
    [InlineData(BingoRewardKind.Gold, 9_000u)]
    [InlineData(BingoRewardKind.Gold, uint.MaxValue)]
    [InlineData(BingoRewardKind.Experience, 5_000u)]
    public async Task ACompletedCardPaysItsGoldOrExperienceUpToTheMostTheClientCanBeSent(BingoRewardKind kind, uint amount)
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoBuyersAsync(store);
        var card = await CompletedCardAsync(store, kimi, new BingoRewardDefinition(kind, amount, 1, 0, 0, 0, 0));
        var before = (await store.FindByIdAsync(kimi, Cancel))!.Info;

        var claim = await ((IBingoStore)store).ClaimAsync(kimi, card.CardId, PlayedCard, [], UsedAt, Cancel);

        Assert.Equal(BingoClaimOutcome.Claimed, claim.Outcome);
        Assert.Empty(claim.Changed);
        Assert.Equal(before.Level, claim.LevelBefore);
        var after = (await (await ReopenAsync(store)).FindByIdAsync(kimi, Cancel))!.Info;
        Assert.Equal((after.Level, after.CurrentExperience, after.Gold), (claim.Progress!.Value.Level, claim.Progress.Value.Experience, claim.Progress.Value.Gold));
        if (kind == BingoRewardKind.Gold)
        {
            Assert.Equal((uint)Math.Min((ulong)before.Gold + amount, uint.MaxValue), after.Gold);
            Assert.Equal((before.Level, before.CurrentExperience), (after.Level, after.CurrentExperience));
        }
        else
        {
            Assert.Equal((before.CurrentExperience + amount, before.Gold), (after.CurrentExperience, after.Gold));
            Assert.True(after.Level > before.Level);
        }
    }

    [Fact]
    public async Task ACardNotCompleteOrWhoseItemDoesNotFitGivesNothingAndStays()
    {
        var store = await NewStoreAsync();
        var (kimi, rong) = await TwoBuyersAsync(store);
        var empty = await CardOfAsync(store, kimi, GoldReward);
        var complete = await CompletedCardAsync(store, kimi, new BingoRewardDefinition(BingoRewardKind.Item, 520_001, 1, 1, 0, 0, 0));
        var full = (await ((IInventoryStore)store).GrantAsync(kimi,
            [.. Enumerable.Range(0, InventoryCapacity.Of(InventoryKind.Items)).Select(index => Grant((uint)(530_100 + index)))], GrantedAt, Cancel)).Items;
        var cards = (IBingoStore)store;

        var results = new[]
        {
            await cards.ClaimAsync(kimi, empty.CardId, PlayedCard, [], UsedAt, Cancel),
            await cards.ClaimAsync(kimi, complete.CardId, PlayedCard, [Grant(520_001)], UsedAt, Cancel),
            await cards.ClaimAsync(rong, complete.CardId, PlayedCard, [Grant(520_001)], UsedAt, Cancel),
        };

        Assert.Equal([BingoClaimOutcome.NotComplete, BingoClaimOutcome.InventoryFull, BingoClaimOutcome.NoSuchCard], results.Select(result => result.Outcome));
        var reopened = await ReopenAsync(store);
        Assert.Equal([empty, complete], await ((IBingoStore)reopened).ReadCardsAsync(kimi, Cancel));
        Assert.Equal(full, await ((IInventoryStore)reopened).ReadItemsAsync(kimi, Cancel));
    }

    [Fact]
    public async Task OfManySimultaneousClaimsOfOneCardOnlyOneIsPaid()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoBuyersAsync(store);
        var card = await CompletedCardAsync(store, kimi, GoldReward);
        var before = (await store.FindByIdAsync(kimi, Cancel))!.Info.Gold;

        var results = await Race(async _ => (await ((IBingoStore)store).ClaimAsync(kimi, card.CardId, PlayedCard, [], UsedAt, Cancel)).Outcome);

        Assert.Single(results, BingoClaimOutcome.Claimed);
        Assert.All(results.Where(result => result != BingoClaimOutcome.Claimed), result => Assert.Equal(BingoClaimOutcome.NoSuchCard, result));
        Assert.Equal(before + 9_000, (await store.FindByIdAsync(kimi, Cancel))!.Info.Gold);
    }

    // A card whose middle row and ring are full, its materials used up.
    private static async Task<StoredBingoCard> CompletedCardAsync(object store, uint characterId, BingoRewardDefinition reward)
    {
        var card = await CardOfAsync(store, characterId, reward);
        var owned = await GiveMaterialsAsync(store, characterId, gems: 4);
        foreach (var (cell, item) in new[] { (3, Gem), (5, Gem), (8, Ring) })
        {
            card = (await ((IBingoStore)store).FillCellAsync(characterId, card.CardId, PlayedCard.Cells[cell], Material(owned, item), UsedAt, Cancel))!.Card;
        }

        return card;
    }

    private static async Task<StoredBingoCard> CardOfAsync(object store, uint characterId, BingoRewardDefinition reward) =>
        (await ((IShopStore)store).BuyAsync(characterId, CardRow, [], reward, BoughtAt, Cancel)).Card!;

    private static async Task<IReadOnlyList<StoredItem>> GiveMaterialsAsync(object store, uint characterId, ushort gems) =>
        (await ((IInventoryStore)store).GrantAsync(
            characterId, [new ItemGrant(Gem, gems, Days: null, WornAs: null, 0, 0, 0, InventoryKind.Bingo), Grant(Ring)], GrantedAt, Cancel)).Items;

    // The stack of an item, as its owner's client names it.
    private static BingoMaterial Material(IReadOnlyList<StoredItem> owned, uint itemId)
    {
        var item = owned.Single(item => item.Details.ItemId == itemId);
        return new BingoMaterial(item.ItemUid, item.Place.Kind, itemId);
    }
}
