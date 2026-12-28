using OpenTaan.GameServer.Accounts;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Inventories;
using OpenTaan.GameServer.Sessions;
using OpenTaan.GameServer.Shop;
using OpenTaan.Protocol;
using OpenTaan.Protocol.Accounts;
using OpenTaan.Protocol.Characters;
using OpenTaan.Protocol.Items;
using OpenTaan.Protocol.Lobby;
using OpenTaan.Protocol.Shop;
using static OpenTaan.Tests.GameServer.Playing;

namespace OpenTaan.Tests.GameServer;

/// <summary>
/// Buying from the shop through real sessions on loopback sockets, from the invented rows of
/// <see cref="SessionHarness.TestShop"/>. Every value is invented.
/// </summary>
public sealed class ShopFlowTests
{
    // A zone ahead of UTC, so that a time shown in UTC by mistake shows.
    private static readonly TimeZoneInfo Hanoi = TimeZoneInfo.CreateCustomTimeZone("Test +07:00", TimeSpan.FromHours(7), "Test +07:00", "Test +07:00");

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task BuyingToWearChargesTheGoldThenSendsItAndEachInventoryChangedAndAnswersLast()
    {
        var shop = Shop();
        await using var player = await ArriveAsync(shop.Services, 0, "Kimi");
        var kimi = player.CharacterIds[0];
        var worn = Assert.Single((await shop.Characters.GrantAsync(kimi, [new(510_001, 1, null, 1, 0, 0, 0)], shop.Time.GetUtcNow(), Cancel)).Items);

        await player.SendAsync(Buy(0, kimi, 7001, wears: true, first: ToWear(0, part: 1, 4, 5, 6)));

        Assert.Equal(PcUpdateMoney.GoldOf(0, 3_500), await player.ReceiveAsync<PcUpdateMoney>(PcUpdateMoney.TryRead));
        var equipment = await player.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead);
        var bought = Assert.Single(equipment.Inventory.Items);
        Assert.Equal(
            new InventoryItem(bought.ItemUid, 1, 520_001, 1, 0, Shown(22), 4, 5, 6),
            bought);
        Assert.Equal(new PcUpdateInventory(0, Inventory(0, InventoryKind.Equipment, bought)), equipment);
        Assert.Equal(
            new PcUpdateInventory(0, Inventory(0, InventoryKind.Items, new InventoryItem(worn.ItemUid, 0, 510_001, 1, 0, GameDateTime.Never, 0, 0, 0))),
            await player.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead));
        Assert.Equal(new PrShopBuyItem(BuyStatus.Bought, true, 7001), await player.ReceiveAsync<PrShopBuyItem>(PrShopBuyItem.TryRead));
        Assert.Equal(3_500u, (await shop.Characters.FindByIdAsync(kimi, Cancel))!.Info.Gold);
    }

    [Fact]
    public async Task AnItemBoughtIsKeptAndSentWithTheAbilitiesItShouldHave()
    {
        var shop = Shop(catalog: new ShopCatalog(
            [new ShopRow(7020, ShopCurrency.Gold, 10, [new ShopRowItem(SessionHarness.RingId, 1), new ShopRowItem(SessionHarness.NecklaceId, 1)])],
            SessionHarness.TestItems, SessionHarness.TestBingo));
        await using var player = await ArriveAsync(shop.Services, 0, "Kimi");

        await player.SendAsync(Buy(0, player.CharacterIds[0], 7020) with { Price = 10 });

        await player.ReceiveAsync<PcUpdateMoney>(PcUpdateMoney.TryRead);
        var items = (await player.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead)).Inventory.Items;
        Assert.Equal(3, items[0].Options!.Options.Count);
        Assert.Equal(new OptionList([new ItemOption(AbilityTypes.Necklace, 1)]), items[1].Options);
        Assert.Equal(items.Select(item => item.Options), (await shop.Characters.ReadItemsAsync(player.CharacterIds[0], Cancel)).Select(item => item.Details.Options));
    }

    [Fact]
    public async Task BuyingForCashTellsTheAccountsCashAndTheConnectionAnswersWithItFromThenOn()
    {
        var shop = Shop();
        await using var player = await ArriveAsync(shop.Services, 0, "Kimi", "Rong");
        var rong = player.CharacterIds[1];

        await player.SendAsync(Buy(1, rong, 7003));

        Assert.Equal(new PcUpdateCash(1_100, 1), await player.ReceiveAsync<PcUpdateCash>(PcUpdateCash.TryRead));
        var items = await player.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead);
        Assert.Equal((1, InventoryTypeIds.Of(1, InventoryKind.Items)), (items.CharacterSlot, items.Inventory.InventoryTypeId));
        Assert.Equal([520_002u], items.Inventory.Items.Select(item => item.ItemId));
        Assert.Equal(new PrShopBuyItem(BuyStatus.Bought, false, 7003), await player.ReceiveAsync<PrShopBuyItem>(PrShopBuyItem.TryRead));

        foreach (var (slot, cash) in new[] { (0u, 2_000u), (1u, 1_100u) })
        {
            await player.SendAsync(new PcUpdateCash(0, slot));
            Assert.Equal(new PcUpdateCash(cash, slot), await player.ReceiveAsync<PcUpdateCash>(PcUpdateCash.TryRead));
        }
    }

    // A tenth more for a necklace that has not expired, rounded down, and only on what cash buys.
    [Theory]
    [InlineData(ShopCurrency.Cash, null, 27_015u, 32_015u)]
    [InlineData(ShopCurrency.Cash, 1, 27_015u, 34_716u)]
    [InlineData(ShopCurrency.Cash, 0, 27_015u, 32_015u)]
    [InlineData(ShopCurrency.LeagueMoney, 1, 27_015u, 32_015u)]
    [InlineData(ShopCurrency.Cash, 1, uint.MaxValue, uint.MaxValue)]
    public async Task TheGoldARowGivesIsPaidAndToldAfterItsPriceWithATenthMoreForANecklaceOnACashPurchase(
        ShopCurrency currency, int? necklaceDaysLeft, uint given, uint expected)
    {
        var shop = Shop(catalog: new ShopCatalog([new ShopRow(7021, currency, 10, [new ShopRowItem(520_001, 1)], GivenGold: given)]));
        await using var player = await ArriveAsync(shop.Services, 0, "Kimi");
        var kimi = player.CharacterIds[0];
        if (necklaceDaysLeft is { } left)
        {
            await shop.Characters.GrantAsync(kimi,
                [new(SessionHarness.NecklaceId, 1, Days: 1, WornAs: 12, 0, 0, 0) { Options = new OptionList([new ItemOption(AbilityTypes.Necklace, 1)]) }],
                shop.Time.GetUtcNow().AddDays(left - 1), Cancel);
        }

        await player.SendAsync(Buy(0, kimi, 7021) with { Price = 10 });

        if (currency == ShopCurrency.Cash)
        {
            Assert.Equal(new PcUpdateCash(1_990, 0), await player.ReceiveAsync<PcUpdateCash>(PcUpdateCash.TryRead));
        }
        else
        {
            await player.ReceiveAsync<PcUpdateMoney>(PcUpdateMoney.TryRead);
        }

        Assert.Equal(PcUpdateMoney.GoldOf(0, expected), await player.ReceiveAsync<PcUpdateMoney>(PcUpdateMoney.TryRead));
        await player.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead);
        Assert.Equal(new PrShopBuyItem(BuyStatus.Bought, false, 7021), await player.ReceiveAsync<PrShopBuyItem>(PrShopBuyItem.TryRead));
        Assert.Equal(expected, (await shop.Characters.FindByIdAsync(kimi, Cancel))!.Info.Gold);
    }

    [Fact]
    public async Task TheGemsARowGivesWithItsItemGoToTheBingoInventoryAndJoinTheStackOfTheSameGem()
    {
        var shop = Shop();
        await using var player = await ArriveAsync(shop.Services, 0, "Kimi");
        var kimi = player.CharacterIds[0];

        // The client names the items page for the gems too.
        await player.SendAsync(Buy(0, kimi, 7006, wears: true, second: ToWear(0, part: 16, 4, 5, 6)));

        Assert.Equal(new PcUpdateCash(1_920, 0), await player.ReceiveAsync<PcUpdateCash>(PcUpdateCash.TryRead));
        var page = await player.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead);
        Assert.Equal(InventoryTypeIds.Of(0, InventoryKind.Items), page.Inventory.InventoryTypeId);
        Assert.Equal([520_005u], page.Inventory.Items.Select(item => item.ItemId));
        var bingo = await player.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead);
        Assert.Equal(InventoryTypeIds.Of(0, InventoryKind.Bingo), bingo.Inventory.InventoryTypeId);
        var gems = Assert.Single(bingo.Inventory.Items);
        Assert.Equal((0, SessionHarness.BingoMaterialId, (ushort)3, GameDateTime.Never, (ushort)0), (gems.Position, gems.ItemId, gems.Quantity, gems.ExpiresAt, gems.Variant1));
        Assert.Equal(new PrShopBuyItem(BuyStatus.Bought, true, 7006), await player.ReceiveAsync<PrShopBuyItem>(PrShopBuyItem.TryRead));

        await player.SendAsync(Buy(0, kimi, 7007));

        Assert.Equal(4_600u, (await player.ReceiveAsync<PcUpdateMoney>(PcUpdateMoney.TryRead)).Value);
        var more = await player.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead);
        Assert.Equal(InventoryTypeIds.Of(0, InventoryKind.Bingo), more.Inventory.InventoryTypeId);
        Assert.Equal([(SessionHarness.BingoMaterialId, (ushort)23)], more.Inventory.Items.Select(item => (item.ItemId, item.Quantity)));
        Assert.Equal(new PrShopBuyItem(BuyStatus.Bought, false, 7007), await player.ReceiveAsync<PrShopBuyItem>(PrShopBuyItem.TryRead));

        var kept = await shop.Characters.ReadItemsAsync(kimi, Cancel);
        Assert.Equal(
            [(InventoryKind.Items, 520_005u, (ushort)1), (InventoryKind.Bingo, SessionHarness.BingoMaterialId, (ushort)23)],
            kept.Select(item => (item.Place.Kind, item.Details.ItemId, item.Details.Quantity)).OrderBy(item => item.Kind));
    }

    [Fact]
    public async Task BuyingForLeagueMoneyTellsWhatIsLeftOfIt()
    {
        var shop = Shop();
        await using var player = await ArriveAsync(shop.Services, 0, "Kimi");

        await player.SendAsync(Buy(0, player.CharacterIds[0], 7004));

        Assert.Equal(
            new PcUpdateMoney(0, MoneyKind.LeagueMoney, 500, 0, false),
            await player.ReceiveAsync<PcUpdateMoney>(PcUpdateMoney.TryRead));
        await player.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead);
        Assert.Equal(new PrShopBuyItem(BuyStatus.Bought, false, 7004), await player.ReceiveAsync<PrShopBuyItem>(PrShopBuyItem.TryRead));
    }

    [Fact]
    public async Task ARowOfTwoItemsGivesBothEachAsItsOwnEntrySaysAndAnItemNotWornGoesToTheItemsPage()
    {
        var shop = Shop();
        await using var player = await ArriveAsync(shop.Services, 0, "Kimi");
        var kimi = player.CharacterIds[0];

        // The second item cannot be worn, as the client says by naming the part after the last.
        await player.SendAsync(Buy(0, kimi, 7005, wears: true, first: ToWear(0, part: 2, 1, 2, 3), second: ToWear(0, part: 16)));
        await player.ReceiveAsync<PcUpdateMoney>(PcUpdateMoney.TryRead);
        var equipment = await player.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead);
        var items = await player.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead);
        await player.ReceiveAsync<PrShopBuyItem>(PrShopBuyItem.TryRead);

        Assert.Equal((2, 520_004u, (ushort)1, (ushort)2, (ushort)3), Single(equipment));
        Assert.Equal((0, 530_002u, (ushort)0, (ushort)0, (ushort)0), Single(items));

        // Without asking to wear it, even an item the client names a part for goes to the items page.
        await player.SendAsync(Buy(0, kimi, 7001, first: ToWear(0, part: 3)));
        await player.ReceiveAsync<PcUpdateMoney>(PcUpdateMoney.TryRead);
        var page = await player.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead);
        Assert.Equal(InventoryTypeIds.Of(0, InventoryKind.Items), page.Inventory.InventoryTypeId);
        Assert.Equal([530_002u, 520_001u], page.Inventory.Items.Select(item => item.ItemId));
        await player.ReceiveAsync<PrShopBuyItem>(PrShopBuyItem.TryRead);
    }

    [Fact]
    public async Task AnItemBoughtToWearShowsEveryoneInTheLobbyTheNewLook()
    {
        var shop = Shop();
        await using var player = await ArriveAsync(shop.Services, ChannelId, "Kimi");
        await EnterLobbyAsync(player);
        await using var watcher = await ArriveAsync(shop.Services, ChannelId, "Rong");
        await EnterLobbyAsync(watcher, player);

        await player.SendAsync(Buy(0, player.CharacterIds[0], 7001, wears: true, first: ToWear(0, part: 1, 7, 8, 9)));

        await player.ReceiveAsync<PcUpdateMoney>(PcUpdateMoney.TryRead);
        await player.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead);
        foreach (var seer in new[] { player, watcher })
        {
            Assert.Equal(player.CharacterIds, (await seer.ReceiveAsync<PcLobbyUpdateUserList>(PcLobbyUpdateUserList.TryRead)).RemovedCharacterIds);
            var added = await seer.ReceiveAsync<PcLobbyUpdateUserList>(PcLobbyUpdateUserList.TryRead);
            Assert.Equal(new AppearanceSlot(520_001, 7, 8, 9), Assert.Single(added.Appearances).Slots[1]);
        }

        await player.ReceiveAsync<PrShopBuyItem>(PrShopBuyItem.TryRead);
    }

    [Theory]
    [InlineData(ShopCurrency.Gold, BuyStatus.NotEnoughGold)]
    [InlineData(ShopCurrency.LeagueMoney, BuyStatus.NotEnoughGold)]
    [InlineData(ShopCurrency.Cash, BuyStatus.NotEnoughCash)]
    public async Task TooLittleOfARowsCurrencyIsRefusedWithItsMessageAndChangesNothing(ShopCurrency currency, BuyStatus status)
    {
        var shop = Shop(gold: 1_000, leagueMoney: 100, cash: 500);
        await using var player = await ArriveAsync(shop.Services, 0, "Kimi");
        var row = currency switch { ShopCurrency.Gold => 7001u, ShopCurrency.LeagueMoney => 7004u, _ => 7003u };

        await player.SendAsync(Buy(0, player.CharacterIds[0], row));

        Assert.Equal(new PrShopBuyItem(status, false, row), await player.ReceiveAsync<PrShopBuyItem>(PrShopBuyItem.TryRead));
        await QuietAsync(player);
        await ExpectNothingBoughtAsync(shop, player, gold: 1_000, leagueMoney: 100, cash: 500);
    }

    [Fact]
    public async Task ABuyThatDoesNotFitIsRefusedWithItsMessageAndChargesNothing()
    {
        var shop = Shop();
        await using var player = await ArriveAsync(shop.Services, 0, "Kimi");
        var kimi = player.CharacterIds[0];
        var page = InventoryCapacity.Of(InventoryKind.Items);
        await shop.Characters.GrantAsync(kimi, [.. Enumerable.Range(0, page).Select(index => new ItemGrant((uint)(500_100 + index), 1, null, null, 0, 0, 0))],
            shop.Time.GetUtcNow(), Cancel);

        await player.SendAsync(Buy(0, kimi, 7001));

        Assert.Equal(new PrShopBuyItem(BuyStatus.InventoryFull, false, 7001), await player.ReceiveAsync<PrShopBuyItem>(PrShopBuyItem.TryRead));
        await QuietAsync(player);
        Assert.Equal(5_000u, (await shop.Characters.FindByIdAsync(kimi, Cancel))!.Info.Gold);
        Assert.Equal(page, (await shop.Characters.ReadItemsAsync(kimi, Cancel)).Count);
    }

    [Fact]
    public async Task ABuyTheServerCannotHonourIsAnsweredWithTheGenericErrorAndChangesNothing()
    {
        var shop = Shop();
        await using var player = await ArriveAsync(shop.Services, 0, "Kimi");
        await using var other = await ArriveAsync(shop.Services, 0, "Rong");
        var kimi = player.CharacterIds[0];
        PqShopBuyItem[] refused =
        [
            Buy(0, kimi, 9999),
            Buy(0, kimi, 7001) with { Price = 1_499 },
            Buy(0, other.CharacterIds[0], 7001),
            Buy(1, kimi, 7001),
            Buy(0, kimi, 7001, wears: true, first: ToWear(1, part: 1)),

            // Hair worn as a hat, a hat with a gem worn too, and an item the table does not have.
            Buy(0, kimi, 7001, wears: true, first: ToWear(0, part: 2)),
            Buy(0, kimi, 7005, wears: true, first: ToWear(0, part: 2), second: ToWear(0, part: 2)),
            Buy(0, kimi, 7004, wears: true, first: ToWear(0, part: 2)),
            Buy(0, kimi, 7001, first: ToItems(0) with { ItemInventoryTypeId = InventoryTypeIds.Of(0, InventoryKind.Equipment) }),
            Buy(0, kimi, 7005, second: ToItems(1)),
        ];

        foreach (var request in refused)
        {
            await player.SendAsync(request);
            Assert.Equal(
                new PrShopBuyItem(BuyStatus.Failed, request.WearsAfterBuying, request.ShopItemId),
                await player.ReceiveAsync<PrShopBuyItem>(PrShopBuyItem.TryRead));
        }

        await QuietAsync(player, other);
        foreach (var buyer in new[] { player, other })
        {
            await ExpectNothingBoughtAsync(shop, buyer, gold: 5_000, leagueMoney: 700, cash: 2_000);
        }
    }

    [Fact]
    public async Task ARowWhoseItemsWouldOutlastTheClientsCalendarIsNotSold()
    {
        var shop = Shop(catalog: new ShopCatalog([new ShopRow(7009, ShopCurrency.Gold, 1, [new ShopRowItem(520_009, 1, Days: 30_000)])]));
        await using var player = await ArriveAsync(shop.Services, 0, "Kimi");

        await player.SendAsync(Buy(0, player.CharacterIds[0], 7009) with { Price = 1 });

        Assert.Equal(new PrShopBuyItem(BuyStatus.Failed, false, 7009), await player.ReceiveAsync<PrShopBuyItem>(PrShopBuyItem.TryRead));
        await QuietAsync(player);
        await ExpectNothingBoughtAsync(shop, player, gold: 5_000, leagueMoney: 700, cash: 2_000);
    }

    [Fact]
    public async Task AServerWithNoShopSellsNothing()
    {
        var shop = Shop(catalog: ShopCatalog.Closed);
        await using var player = await ArriveAsync(shop.Services, 0, "Kimi");

        await player.SendAsync(Buy(0, player.CharacterIds[0], 7001));

        Assert.Equal(new PrShopBuyItem(BuyStatus.Failed, false, 7001), await player.ReceiveAsync<PrShopBuyItem>(PrShopBuyItem.TryRead));
        await ExpectNothingBoughtAsync(shop, player, gold: 5_000, leagueMoney: 700, cash: 2_000);
    }

    // A server whose characters start with these balances, on a clock that starts at
    // 12:00:01.5 UTC on 15 January 2026, a moment between two steps.
    private static ShopServer Shop(uint gold = 5_000, uint leagueMoney = 700, uint cash = 2_000, ShopCatalog? catalog = null)
    {
        var accounts = new InMemoryAccountStore(cash);
        var characters = new InMemoryCharacterStore(accounts);
        var time = new ManualTime { Zone = Hanoi };
        time.Advance(TimeSpan.FromMilliseconds(1_500));
        var services = SessionHarness.Services(
            requireRegistration: false,
            store: accounts,
            characterStore: characters,
            characterOptions: new CharacterOptions
            {
                CreatorParts = SessionHarness.ShippedCharacterOptions().CreatorParts,
                Start = new CharacterStart { Gold = gold, LeagueMoney = leagueMoney },
            },
            channelOptions: Channels(),
            time: time,
            shop: catalog);
        return new ShopServer(accounts, characters, time, services);
    }

    private static async Task ExpectNothingBoughtAsync(ShopServer shop, Player player, uint gold, uint leagueMoney, uint cash)
    {
        var kimi = player.CharacterIds[0];
        var character = (await shop.Characters.FindByIdAsync(kimi, Cancel))!;
        Assert.Equal((gold, leagueMoney, (uint?)cash), (character.Info.Gold, character.Info.LeagueMoney, shop.Accounts.CashOf(character.AccountId)));
        Assert.Empty(await shop.Characters.ReadItemsAsync(kimi, Cancel));
    }

    // A request as the client makes one, at the row's price, its items to the items page
    // unless said otherwise.
    private static PqShopBuyItem Buy(byte slot, uint characterId, uint row, bool wears = false, ShopBuyTarget? first = null, ShopBuyTarget? second = null) =>
        new(slot, characterId, wears, row, SessionHarness.TestShop.Find(row)?.Price ?? 0, first ?? ToItems(slot), second ?? ToItems(slot));

    private static ShopBuyTarget ToItems(int slot) =>
        new(InventoryTypeIds.Of(slot, InventoryKind.Items), ShopBuyTarget.NoPart, InventoryTypeIds.Of(slot, InventoryKind.Items), 0, 0, 0);

    private static ShopBuyTarget ToWear(int slot, byte part, ushort variant1 = 0, ushort variant2 = 0, ushort variant3 = 0) =>
        new(InventoryTypeIds.Of(slot, InventoryKind.Equipment), part, InventoryTypeIds.Of(slot, InventoryKind.Items), variant1, variant2, variant3);

    private static Inventory Inventory(int slot, InventoryKind kind, params InventoryItem[] items) =>
        new(InventoryTypeIds.Of(slot, kind), 0, 0, items);

    private static (byte Position, uint ItemId, ushort Variant1, ushort Variant2, ushort Variant3) Single(PcUpdateInventory update)
    {
        var item = Assert.Single(update.Inventory.Items);
        return (item.Position, item.ItemId, item.Variant1, item.Variant2, item.Variant3);
    }

    // 19:00:04 on a day of January 2026 in the zone: the step after an item bought at the
    // clock's start, some whole days later, expires.
    private static GameDateTime Shown(int day) =>
        GameDateTime.FromDateTime(new DateTime(2026, 1, day, 19, 0, 4, DateTimeKind.Unspecified));

    private sealed record ShopServer(InMemoryAccountStore Accounts, InMemoryCharacterStore Characters, ManualTime Time, SessionServices Services);
}
