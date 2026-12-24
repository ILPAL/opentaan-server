using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Inventories;
using OpenTaan.GameServer.Shop;
using OpenTaan.Protocol.Characters;

namespace OpenTaan.Tests.Storage;

public abstract partial class CharacterStoreContract
{
    private const uint StartingGold = 5_000;
    private const uint StartingLeagueMoney = 700;

    private static readonly DateTimeOffset BoughtAt = new(2026, 12, 22, 10, 15, 30, 789, TimeSpan.FromHours(7));

    [Theory]
    [InlineData(ShopCurrency.Gold)]
    [InlineData(ShopCurrency.LeagueMoney)]
    [InlineData(ShopCurrency.Cash)]
    public async Task APurchaseChargesItsPriceInItsCurrencyAndGivesItsItemsOnceReopened(ShopCurrency currency)
    {
        var store = await NewStoreAsync();
        var (kimi, rong) = await TwoBuyersAsync(store);
        var row = Row(7001, currency, 500, new ShopRowItem(520_001, 1, Days: 7), new ShopRowItem(530_001, 2));

        var bought = await ((IShopStore)store).BuyAsync(kimi, row, Grants(row), null, BoughtAt, Cancel);

        Assert.Equal((PurchaseOutcome.Bought, BalanceOf(currency) - 500), (bought.Outcome, bought.Balance));
        Assert.Equal([InventoryKind.Items], bought.Changed);
        var reopened = await ReopenAsync(store);
        Assert.Equal(bought.Items, await ((IInventoryStore)reopened).ReadItemsAsync(kimi, Cancel));
        Assert.Equal(
            [
                (new ItemPlace(InventoryKind.Items, 0), new ItemDetails(520_001, 1, new DateTimeOffset(2026, 12, 29, 3, 15, 30, TimeSpan.Zero), 1, 2, 3)),
                (new ItemPlace(InventoryKind.Items, 1), new ItemDetails(530_001, 2, null, 4, 5, 6)),
            ],
            bought.Items.Select(item => (item.Place, item.Details)));
        var left = Starting();
        left[(int)currency] -= 500;
        Assert.Equal(left, await BalancesAsync(reopened, kimi));
        Assert.Equal(Starting(), await BalancesAsync(reopened, rong));
    }

    [Theory]
    [InlineData(ShopCurrency.Gold, 1_000u, StartingGold - 500 + 1_000)]
    [InlineData(ShopCurrency.Cash, 1_000u, StartingGold + 1_000)]
    [InlineData(ShopCurrency.Cash, uint.MaxValue, uint.MaxValue)]
    public async Task APurchaseGivesTheRowsGoldToItsBuyerUpToTheMostACharacterCanHold(ShopCurrency currency, uint given, uint expected)
    {
        var store = await NewStoreAsync();
        var (kimi, rong) = await TwoBuyersAsync(store);
        var row = Row(7004, currency, 500, new ShopRowItem(520_001, 1)) with { GivenGold = given };

        var bought = await ((IShopStore)store).BuyAsync(kimi, row, Grants(row), null, BoughtAt, Cancel);

        Assert.Equal((PurchaseOutcome.Bought, BalanceOf(currency) - 500, expected), (bought.Outcome, bought.Balance, bought.GoldAfterGift));
        var reopened = await ReopenAsync(store);
        Assert.Equal(expected, (await BalancesAsync(reopened, kimi))[0]);
        Assert.Equal(Starting(), await BalancesAsync(reopened, rong));
    }

    [Fact]
    public async Task ARefusedPurchaseGivesNoGold()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoBuyersAsync(store);
        var row = Row(7004, ShopCurrency.Cash, BalanceOf(ShopCurrency.Cash) + 1, new ShopRowItem(520_001, 1)) with { GivenGold = 1_000 };

        var refused = await ((IShopStore)store).BuyAsync(kimi, row, Grants(row), null, BoughtAt, Cancel);

        Assert.Equal((PurchaseOutcome.NotEnoughMoney, null), (refused.Outcome, refused.GoldAfterGift));
        Assert.Equal(Starting(), await BalancesAsync(await ReopenAsync(store), kimi));
    }

    [Theory]
    [InlineData(ShopCurrency.Gold)]
    [InlineData(ShopCurrency.LeagueMoney)]
    [InlineData(ShopCurrency.Cash)]
    public async Task APurchaseMaySpendAWholeBalanceButNotMoreAndChangesNothingWhenRefused(ShopCurrency currency)
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoBuyersAsync(store);
        var shop = (IShopStore)store;
        var dear = Row(7002, currency, BalanceOf(currency) + 1, new ShopRowItem(520_001, 1));
        var whole = Row(7003, currency, BalanceOf(currency), new ShopRowItem(520_002, 1));

        var refused = await shop.BuyAsync(kimi, dear, Grants(dear), null, BoughtAt, Cancel);
        var unchanged = await BalancesAsync(await ReopenAsync(store), kimi);
        var bought = await shop.BuyAsync(kimi, whole, Grants(whole), null, BoughtAt, Cancel);

        Assert.Equal((PurchaseOutcome.NotEnoughMoney, 0u, 0, 0), (refused.Outcome, refused.Balance, refused.Items.Count, refused.Changed.Count));
        Assert.Equal(Starting(), unchanged);
        Assert.Equal((PurchaseOutcome.Bought, 0u), (bought.Outcome, bought.Balance));
        Assert.Equal([520_002u], (await ((IInventoryStore)await ReopenAsync(store)).ReadItemsAsync(kimi, Cancel)).Select(item => item.Details.ItemId));
    }

    [Fact]
    public async Task APurchaseThatDoesNotFitChargesNothing()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoBuyersAsync(store);
        var page = InventoryCapacity.Of(InventoryKind.Items);
        var full = await ((IInventoryStore)store).GrantAsync(
            kimi, [.. Enumerable.Range(0, page).Select(index => Grant((uint)(500_100 + index)))], GrantedAt, Cancel);
        var row = Row(7001, ShopCurrency.Gold, 100, new ShopRowItem(520_001, 1));

        var refused = await ((IShopStore)store).BuyAsync(kimi, row, Grants(row), null, BoughtAt, Cancel);

        Assert.Equal((PurchaseOutcome.InventoryFull, 0), (refused.Outcome, refused.Items.Count));
        var reopened = await ReopenAsync(store);
        Assert.Equal(Starting(), await BalancesAsync(reopened, kimi));
        Assert.Equal(full.Items, await ((IInventoryStore)reopened).ReadItemsAsync(kimi, Cancel));
    }

    [Fact]
    public async Task AnItemBoughtToWearShowsInTheLookAndTheItemWornThereMovesToTheItemsPage()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoBuyersAsync(store);
        await ((IInventoryStore)store).GrantAsync(kimi, [Grant(510_001, wornAs: 1)], GrantedAt, Cancel);
        var row = Row(7001, ShopCurrency.Gold, 100, new ShopRowItem(520_001, 1, Days: 30));

        var bought = await ((IShopStore)store).BuyAsync(kimi, row, [new ItemGrant(520_001, 1, 30, 1, 1, 2, 3)], null, BoughtAt, Cancel);

        Assert.Equal([InventoryKind.Equipment, InventoryKind.Items], bought.Changed.Order());
        Assert.Equal(
            [(new ItemPlace(InventoryKind.Equipment, 1), 520_001u), (new ItemPlace(InventoryKind.Items, 0), 510_001u)],
            bought.Items.Select(item => (item.Place, item.Details.ItemId)));
        var look = (await (await ReopenAsync(store)).FindByIdAsync(kimi, Cancel))!.Appearance.Slots;
        Assert.Equal(new AppearanceSlot(520_001, 1, 2, 3), look[1]);
    }

    [Fact]
    public async Task ItemsBoughtSeveralAtATimeJoinTheirStack()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoBuyersAsync(store);
        var shop = (IShopStore)store;
        var row = Row(7002, ShopCurrency.Gold, 100, new ShopRowItem(530_001, 5));

        await shop.BuyAsync(kimi, row, Grants(row), null, BoughtAt, Cancel);
        var again = await shop.BuyAsync(kimi, row, Grants(row), null, BoughtAt, Cancel);

        Assert.Equal([InventoryKind.Items], again.Changed);
        var kept = Assert.Single(await ((IInventoryStore)await ReopenAsync(store)).ReadItemsAsync(kimi, Cancel));
        Assert.Equal((530_001u, (ushort)10), (kept.Details.ItemId, kept.Details.Quantity));
        Assert.Equal(StartingGold - 200, (await BalancesAsync(store, kimi))[(int)ShopCurrency.Gold]);
    }

    [Fact]
    public async Task NoCharacterThatDoesNotExistBuysAnything()
    {
        var store = await NewStoreAsync();
        var (kimi, rong) = await TwoBuyersAsync(store);
        Assert.True(await store.DeleteAsync(1001, kimi, Cancel));
        var row = Row(7001, ShopCurrency.Cash, 100, new ShopRowItem(520_001, 1));

        foreach (var nobody in new[] { kimi, rong + 1, 0u })
        {
            var refused = await ((IShopStore)store).BuyAsync(nobody, row, Grants(row), null, BoughtAt, Cancel);
            Assert.Equal((PurchaseOutcome.NoSuchCharacter, 0), (refused.Outcome, refused.Items.Count));
        }

        Assert.Equal(StartingCash, await CashOfAsync(1001));
    }

    [Fact]
    public async Task OfManySimultaneousPurchasesNoTwoSpendTheSameGold()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoBuyersAsync(store);
        var row = Row(7001, ShopCurrency.Gold, StartingGold / 10, new ShopRowItem(520_001, 1));

        var results = await Race(async _ => await ((IShopStore)store).BuyAsync(kimi, row, Grants(row), null, BoughtAt, Cancel));

        Assert.Equal(10, results.Count(result => result.Outcome == PurchaseOutcome.Bought));
        Assert.All(results.Where(result => result.Outcome != PurchaseOutcome.Bought), result => Assert.Equal(PurchaseOutcome.NotEnoughMoney, result.Outcome));
        Assert.Equal(
            Enumerable.Range(0, 10).Select(spent => StartingGold - ((uint)(spent + 1) * row.Price)),
            results.Where(result => result.Outcome == PurchaseOutcome.Bought).Select(result => result.Balance).OrderDescending());
        var reopened = await ReopenAsync(store);
        Assert.Equal(0u, (await BalancesAsync(reopened, kimi))[(int)ShopCurrency.Gold]);
        Assert.Equal(10, (await ((IInventoryStore)reopened).ReadItemsAsync(kimi, Cancel)).Count);
    }

    // Two characters with gold and league money to spend, on accounts with cash.
    private async Task<(uint Kimi, uint Rong)> TwoBuyersAsync(ICharacterStore store)
    {
        await GivenAccountsAsync(1001, 1002);
        var kimi = (await store.CreateAsync(1001, "Kimi", id => Rich(NewCharacter(id, 1001, "Kimi")), Cancel)).Character!.CharacterId;
        var rong = (await store.CreateAsync(1002, "Rồng", id => Rich(NewCharacter(id, 1002, "Rồng")), Cancel)).Character!.CharacterId;
        return (kimi, rong);
    }

    // What a character can spend in each currency, in the order of their values.
    private async Task<uint[]> BalancesAsync(ICharacterStore store, uint characterId)
    {
        var character = (await store.FindByIdAsync(characterId, Cancel))!;
        return [character.Info.Gold, await CashOfAsync(character.AccountId), character.Info.LeagueMoney];
    }

    // What every buyer can spend at first, as BalancesAsync lists it.
    private static uint[] Starting() => [StartingGold, StartingCash, StartingLeagueMoney];

    private static Character Rich(Character character) =>
        character with { Info = character.Info with { Gold = StartingGold, LeagueMoney = StartingLeagueMoney } };

    private static uint BalanceOf(ShopCurrency currency) => Starting()[(int)currency];

    private static ShopRow Row(uint shopItemId, ShopCurrency currency, uint price, params ShopRowItem[] items) => new(shopItemId, currency, price, items);

    // The row's items on the items page, the first coloured 1, 2, 3 and the second 4, 5, 6.
    private static ItemGrant[] Grants(ShopRow row) =>
        [.. row.Items.Select((item, line) => new ItemGrant(item.ItemId, item.Quantity, item.Days, null,
            (ushort)((3 * line) + 1), (ushort)((3 * line) + 2), (ushort)((3 * line) + 3)))];
}
