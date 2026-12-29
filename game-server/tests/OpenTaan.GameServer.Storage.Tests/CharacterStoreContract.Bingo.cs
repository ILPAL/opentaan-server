using OpenTaan.GameServer.Bingo;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Inventories;
using OpenTaan.GameServer.Shop;
using OpenTaan.Protocol.Bingo;

namespace OpenTaan.Tests.Storage;

public abstract partial class CharacterStoreContract
{
    private const int MostCards = 10;

    private static readonly BingoRewardDefinition GoldReward = new(BingoRewardKind.Gold, 9_000, 1, 0, 0, 0, 0);

    private static readonly ShopRow CardRow = new(7010, ShopCurrency.Gold, 100, [], BingoCardId: 81);

    [Fact]
    public async Task ACardBoughtIsKeptWithTheRewardDrawnForItInTheOrderOfPurchase()
    {
        var store = await NewStoreAsync();
        var (kimi, rong) = await TwoBuyersAsync(store);
        BingoRewardDefinition[] rewards =
        [
            new(BingoRewardKind.Item, 520_001, uint.MaxValue, 2, uint.MaxValue, 5, 6, Days: ushort.MaxValue),
            new(BingoRewardKind.Item, 520_002, 3, 1, 1, 2, 3, Expires: new DateTime(2009, 1, 31, 23, 59, 56)),
            GoldReward,
        ];

        var cards = new List<StoredBingoCard>();
        foreach (var (reward, index) in rewards.Select((reward, index) => (reward, index)))
        {
            var bought = await ((IShopStore)store).BuyAsync(kimi, CardRow with { BingoCardId = (uint)(81 + index) }, [], reward, BoughtAt, Cancel);
            Assert.Equal((PurchaseOutcome.Bought, StartingGold - (100 * (uint)(index + 1))), (bought.Outcome, bought.Balance));
            Assert.Empty(bought.Changed);
            Assert.Equal(((uint)(81 + index), reward), (bought.Card!.CardDefId, bought.Card.Reward));
            cards.Add(bought.Card);
        }

        var reopened = (IBingoStore)await ReopenAsync(store);
        Assert.Equal(cards, await reopened.ReadCardsAsync(kimi, Cancel));
        Assert.Equal(3, cards.Select(card => card.CardId).Distinct().Count());
        Assert.Empty(await reopened.ReadCardsAsync(rong, Cancel));
        Assert.Empty(await reopened.ReadCardsAsync(rong + 1, Cancel));
    }

    [Fact]
    public async Task ARowMayGiveAnItemWithItsCardAndGivesNeitherWhenTheItemDoesNotFit()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoBuyersAsync(store);
        var row = CardRow with { Items = [new ShopRowItem(520_001, 1)] };

        var bought = await ((IShopStore)store).BuyAsync(kimi, row, Grants(row), GoldReward, BoughtAt, Cancel);
        await ((IInventoryStore)store).GrantAsync(kimi,
            [.. Enumerable.Range(1, InventoryCapacity.Of(InventoryKind.Items) - 1).Select(index => Grant((uint)(500_100 + index)))], GrantedAt, Cancel);
        var full = await ((IShopStore)store).BuyAsync(kimi, row, Grants(row), GoldReward, BoughtAt, Cancel);

        Assert.Equal([InventoryKind.Items], bought.Changed);
        Assert.Equal((PurchaseOutcome.InventoryFull, null), (full.Outcome, full.Card));
        Assert.Equal([bought.Card!], await ((IBingoStore)await ReopenAsync(store)).ReadCardsAsync(kimi, Cancel));
        Assert.Equal(StartingGold - 100, (await BalancesAsync(store, kimi))[(int)ShopCurrency.Gold]);
    }

    [Fact]
    public async Task OfManySimultaneousPurchasesACharacterGetsNoMoreCardsThanItCanHaveAndPaysForNoOthers()
    {
        var store = await NewStoreAsync();
        var (kimi, rong) = await TwoBuyersAsync(store);

        var results = await Race(async _ => await ((IShopStore)store).BuyAsync(kimi, CardRow, [], GoldReward, BoughtAt, Cancel));

        Assert.Equal(MostCards, results.Count(result => result.Outcome == PurchaseOutcome.Bought));
        Assert.True(results.Length > MostCards);
        Assert.All(results.Where(result => result.Outcome != PurchaseOutcome.Bought), result => Assert.Equal(PurchaseOutcome.BingoCardsFull, result.Outcome));
        var cards = await ((IBingoStore)store).ReadCardsAsync(kimi, Cancel);
        Assert.Equal(MostCards, cards.Count);
        Assert.Equal(StartingGold - (100 * MostCards), (await BalancesAsync(store, kimi))[(int)ShopCurrency.Gold]);

        // The most is each character's own, and a card thrown away makes room for another.
        Assert.Equal(PurchaseOutcome.Bought, (await ((IShopStore)store).BuyAsync(rong, CardRow, [], GoldReward, BoughtAt, Cancel)).Outcome);
        Assert.True(await ((IBingoStore)store).DeleteCardAsync(kimi, cards[3].CardId, Cancel));
        Assert.Equal(PurchaseOutcome.Bought, (await ((IShopStore)store).BuyAsync(kimi, CardRow, [], GoldReward, BoughtAt, Cancel)).Outcome);
    }

    [Fact]
    public async Task ACharacterWithTheMostCardsStillBuysARowThatSellsNone()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoBuyersAsync(store);
        for (var card = 0; card < MostCards; card++)
        {
            await ((IShopStore)store).BuyAsync(kimi, CardRow, [], GoldReward, BoughtAt, Cancel);
        }

        var row = Row(7001, ShopCurrency.Gold, 100, new ShopRowItem(520_001, 1));

        Assert.Equal(PurchaseOutcome.Bought, (await ((IShopStore)store).BuyAsync(kimi, row, Grants(row), null, BoughtAt, Cancel)).Outcome);
    }

    [Theory]
    [InlineData(null, PurchaseOutcome.Bought)]
    [InlineData(1, PurchaseOutcome.Bought)]
    [InlineData(2, PurchaseOutcome.LevelTooLow)]
    public async Task ACharacterBelowARowsLowestLevelIsRefusedItAndPaysNothing(int? minimumLevel, PurchaseOutcome expected)
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoBuyersAsync(store);

        var result = await ((IShopStore)store).BuyAsync(
            kimi, CardRow with { MinimumLevel = (ushort?)minimumLevel }, [], GoldReward, BoughtAt, Cancel);

        Assert.Equal(expected, result.Outcome);
        var paid = expected == PurchaseOutcome.Bought ? 100u : 0u;
        Assert.Equal(StartingGold - paid, (await BalancesAsync(await ReopenAsync(store), kimi))[(int)ShopCurrency.Gold]);
        Assert.Equal(paid == 0 ? 0 : 1, (await ((IBingoStore)store).ReadCardsAsync(kimi, Cancel)).Count);
    }

    [Fact]
    public async Task OnlyTheCharacterWhoseCardItIsThrowsItAwayAndOnlyOnce()
    {
        var store = await NewStoreAsync();
        var (kimi, rong) = await TwoBuyersAsync(store);
        var first = (await ((IShopStore)store).BuyAsync(kimi, CardRow, [], GoldReward, BoughtAt, Cancel)).Card!;
        var second = (await ((IShopStore)store).BuyAsync(kimi, CardRow, [], GoldReward, BoughtAt, Cancel)).Card!;
        var cards = (IBingoStore)store;

        Assert.False(await cards.DeleteCardAsync(rong, first.CardId, Cancel));
        Assert.True(await cards.DeleteCardAsync(kimi, first.CardId, Cancel));
        Assert.False(await cards.DeleteCardAsync(kimi, first.CardId, Cancel));

        Assert.Equal([second], await ((IBingoStore)await ReopenAsync(store)).ReadCardsAsync(kimi, Cancel));
    }

    [Fact]
    public async Task ACardIsNotSoldWithoutARewardNorARewardWithoutACard()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoBuyersAsync(store);
        var row = Row(7001, ShopCurrency.Gold, 100, new ShopRowItem(520_001, 1));

        await Assert.ThrowsAsync<ArgumentException>(async () => await ((IShopStore)store).BuyAsync(kimi, CardRow, [], null, BoughtAt, Cancel));
        await Assert.ThrowsAsync<ArgumentException>(async () => await ((IShopStore)store).BuyAsync(kimi, row, Grants(row), GoldReward, BoughtAt, Cancel));

        Assert.Equal(Starting(), await BalancesAsync(store, kimi));
    }

    [Fact]
    public async Task ADeletedCharactersCardsGoWithIt()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoBuyersAsync(store);
        await ((IShopStore)store).BuyAsync(kimi, CardRow, [], GoldReward, BoughtAt, Cancel);

        Assert.True(await store.DeleteAsync(1001, kimi, Cancel));

        Assert.Empty(await ((IBingoStore)await ReopenAsync(store)).ReadCardsAsync(kimi, Cancel));
    }
}
