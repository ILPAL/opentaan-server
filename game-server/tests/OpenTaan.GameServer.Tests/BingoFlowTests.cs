using OpenTaan.GameServer.Accounts;
using OpenTaan.GameServer.Bingo;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Inventories;
using OpenTaan.GameServer.Sessions;
using OpenTaan.GameServer.Shop;
using OpenTaan.Protocol;
using OpenTaan.Protocol.Bingo;
using OpenTaan.Protocol.Characters;
using OpenTaan.Protocol.Items;
using OpenTaan.Protocol.Shop;
using static OpenTaan.Tests.GameServer.Playing;
using BingoRewardDef = OpenTaan.Protocol.Bingo.BingoRewardDef;

namespace OpenTaan.Tests.GameServer;

/// <summary>
/// Buying bingo cards, being sent them and throwing them away, through real sessions on
/// loopback sockets, with the invented cards of <see cref="SessionHarness.TestBingo"/>.
/// </summary>
public sealed class BingoFlowTests
{
    private const uint CardRow = 7010;

    private static readonly BingoRewardDefinition ExpiringReward =
        new(BingoRewardKind.Item, 520_001, 7, 2, uint.MaxValue, 5, 6, Days: 30, Expires: new DateTime(2009, 1, 31, 12, 0, 4));

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ACardBoughtIsPaidForThenSentWithItsCellsAndRewardAndAnsweredLast()
    {
        var server = Server(random: new Drawing(3));
        await using var player = await ArriveAsync(server.Services, 0, "Kimi", "Rong");
        var rong = player.CharacterIds[1];

        await player.SendAsync(Buy(1, rong));

        Assert.Equal(PcUpdateMoney.GoldOf(1, 4_900), await player.ReceiveAsync<PcUpdateMoney>(PcUpdateMoney.TryRead));
        var added = await player.ReceiveAsync<PcAddBingoCard>(PcAddBingoCard.TryRead);
        Assert.Equal(new PrShopBuyItem(BuyStatus.Bought, false, CardRow), await player.ReceiveAsync<PrShopBuyItem>(PrShopBuyItem.TryRead));

        var kept = Assert.Single(await server.Characters.ReadCardsAsync(rong, Cancel));
        Assert.Equal((1, new BingoCard(kept.CardId, SessionHarness.BingoCardId), kept.CardId), (added.CharacterSlot, added.Card, added.Detail.CardId));

        // The fourth of the weights' four is the gold's.
        Assert.Equal(new BingoRewardDef(BingoRewardKind.Gold, 9_000, 1, 0, 0, 0, 0, 0, GameDateTime.Never), added.Detail.Reward);
        Assert.Equal(
            Enumerable.Range(1, 9).Select(position => position switch
            {
                5 => ((byte)5, 0u, 0u, (byte)0, (byte)0, true),
                9 => ((byte)9, 19u, 510_001u, (byte)1, (byte)0, false),
                _ => ((byte)position, (uint)(10 + position), SessionHarness.BingoMaterialId, (byte)2, (byte)0, false),
            }),
            added.Detail.Cells.Select(cell => (cell.Position, cell.ObjectiveId, cell.MaterialItemId, cell.Required, cell.Progress, cell.IsFilled)));
    }

    [Fact]
    public async Task EnteringALobbySendsEachCharacterThatHasCardsAllOfThemEveryTime()
    {
        var server = Server();
        await using var player = await ArriveAsync(server.Services, ChannelId, "Kimi", "Rong");
        var rong = player.CharacterIds[1];
        var first = await GiveAsync(server, rong, ExpiringReward);
        var second = await GiveAsync(server, rong, ExpiringReward with { Days = null, Expires = null });

        for (var entry = 0; entry < 2; entry++)
        {
            await EnterLobbyAsync(player);
            var list = await player.ReceiveAsync<PcSetBingoCardList>(PcSetBingoCardList.TryRead);

            Assert.Equal(1, list.CharacterSlot);
            Assert.Equal([new BingoCard(first.CardId, 81), new BingoCard(second.CardId, 81)], list.Cards);
            Assert.Equal([first.CardId, second.CardId], list.Details.Select(detail => detail.CardId));
            Assert.Equal(
                new BingoRewardDef(BingoRewardKind.Item, 520_001, 7, 2, uint.MaxValue, 5, 6, 30, GameDateTime.FromDateTime(new DateTime(2009, 1, 31, 12, 0, 4))),
                list.Details[0].Reward);
            Assert.Equal((0, GameDateTime.Never), (list.Details[1].Reward.Days, list.Details[1].Reward.ExpiresAt));
            Assert.Equal(18, list.Details.SelectMany(detail => detail.Cells).Select(cell => cell.CellUid).Distinct().Count());
            await QuietAsync(player);
        }
    }

    [Fact]
    public async Task ACardThatIsNotAmongTheServersIsKeptAndNotSent()
    {
        var server = Server();
        await using var player = await ArriveAsync(server.Services, ChannelId, "Kimi");
        await GiveAsync(server, player.CharacterIds[0], ExpiringReward, cardDefId: 99);

        await EnterLobbyAsync(player);

        await QuietAsync(player);
        Assert.Single(await server.Characters.ReadCardsAsync(player.CharacterIds[0], Cancel));
    }

    [Fact]
    public async Task AServerWithNoCardsSendsNoneAndSellsNone()
    {
        var shop = new ShopCatalog([SessionHarness.TestShop.Find(CardRow)!], SessionHarness.TestItems, BingoCatalog.None);
        var server = Server(bingo: BingoCatalog.None, shop: shop);
        await using var player = await ArriveAsync(server.Services, ChannelId, "Kimi");
        await GiveAsync(server, player.CharacterIds[0], ExpiringReward);

        await EnterLobbyAsync(player);
        await player.SendAsync(Buy(0, player.CharacterIds[0]));

        Assert.Equal(new PrShopBuyItem(BuyStatus.Failed, false, CardRow), await player.ReceiveAsync<PrShopBuyItem>(PrShopBuyItem.TryRead));
    }

    [Fact]
    public async Task ACardPastTheMostACharacterCanHaveIsRefusedWithItsMessageAndChargesNothing()
    {
        var server = Server();
        await using var player = await ArriveAsync(server.Services, 0, "Kimi");
        var kimi = player.CharacterIds[0];
        for (var card = 0; card < 10; card++)
        {
            await GiveAsync(server, kimi, ExpiringReward);
        }

        await player.SendAsync(Buy(0, kimi));

        Assert.Equal(new PrShopBuyItem(BuyStatus.BingoLimit, false, CardRow), await player.ReceiveAsync<PrShopBuyItem>(PrShopBuyItem.TryRead));
        await QuietAsync(player);
        Assert.Equal(5_000u, (await server.Characters.FindByIdAsync(kimi, Cancel))!.Info.Gold);
    }

    [Fact]
    public async Task ARowForAHigherLevelIsRefusedAndChargesNothing()
    {
        var server = Server();
        await using var player = await ArriveAsync(server.Services, 0, "Kimi");
        var kimi = player.CharacterIds[0];

        await player.SendAsync(Buy(0, kimi, 7008));

        Assert.Equal(new PrShopBuyItem(BuyStatus.Failed, false, 7008), await player.ReceiveAsync<PrShopBuyItem>(PrShopBuyItem.TryRead));
        await QuietAsync(player);
        Assert.Equal(5_000u, (await server.Characters.FindByIdAsync(kimi, Cancel))!.Info.Gold);
        Assert.Empty(await server.Characters.ReadItemsAsync(kimi, Cancel));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACardThrownAwayIsGoneAndTheAnswerNamesIt(bool afterReward)
    {
        var server = Server();
        await using var player = await ArriveAsync(server.Services, 0, "Kimi");
        var kimi = player.CharacterIds[0];
        var thrown = await GiveAsync(server, kimi, ExpiringReward);
        var left = await GiveAsync(server, kimi, ExpiringReward);

        await player.SendAsync(new PqDeleteBingoCard(0, thrown.CardId, afterReward));

        Assert.Equal(new PrDeleteBingoCard(0, thrown.CardId), await player.ReceiveAsync<PrDeleteBingoCard>(PrDeleteBingoCard.TryRead));
        Assert.Equal([left], await server.Characters.ReadCardsAsync(kimi, Cancel));
    }

    [Fact]
    public async Task ACardTheRewardHasTakenIsSaidToBeGoneAndOneThePlayerThrowsAwayWithoutHavingItIsRefused()
    {
        var server = Server();
        await using var player = await ArriveAsync(server.Services, 0, "Kimi");
        await using var other = await ArriveAsync(server.Services, 0, "Rong");
        var others = await GiveAsync(server, other.CharacterIds[0], ExpiringReward);

        await player.SendAsync(new PqDeleteBingoCard(0, 4_000, AfterReward: true));
        Assert.Equal(new PrDeleteBingoCard(0, 4_000), await player.ReceiveAsync<PrDeleteBingoCard>(PrDeleteBingoCard.TryRead));

        foreach (var refused in new[] { new PqDeleteBingoCard(0, 4_000, false), new(0, others.CardId, false), new(1, others.CardId, false), new(1, 4_000, true) })
        {
            await player.SendAsync(refused);
            Assert.Equal(new PrDeleteBingoCard(refused.CharacterSlot, null), await player.ReceiveAsync<PrDeleteBingoCard>(PrDeleteBingoCard.TryRead));
        }

        Assert.Equal([others], await server.Characters.ReadCardsAsync(other.CharacterIds[0], Cancel));
    }

    private static BingoServer Server(BingoCatalog? bingo = null, ShopCatalog? shop = null, Random? random = null)
    {
        var accounts = new InMemoryAccountStore(0);
        var characters = new InMemoryCharacterStore(accounts);
        var services = SessionHarness.Services(
            requireRegistration: false,
            store: accounts,
            characterStore: characters,
            characterOptions: new CharacterOptions
            {
                CreatorParts = SessionHarness.ShippedCharacterOptions().CreatorParts,
                Start = new CharacterStart { Gold = 5_000 },
            },
            channelOptions: Channels(),
            random: random,
            shop: shop,
            bingo: bingo);
        return new BingoServer(characters, services);
    }

    // Gives a character a card with a chosen reward, for no gold.
    private static async Task<StoredBingoCard> GiveAsync(
        BingoServer server, uint characterId, BingoRewardDefinition reward, uint cardDefId = SessionHarness.BingoCardId) =>
        (await server.Characters.BuyAsync(
            characterId, new ShopRow(1, ShopCurrency.Gold, 0, [], cardDefId), [], reward, DateTimeOffset.UnixEpoch, Cancel)).Card!;

    private static PqShopBuyItem Buy(byte slot, uint characterId, uint row = CardRow)
    {
        var items = InventoryTypeIds.Of(slot, InventoryKind.Items);
        var target = new ShopBuyTarget(items, ShopBuyTarget.NoPart, items, 0, 0, 0);
        return new(slot, characterId, false, row, SessionHarness.TestShop.Find(row)!.Price, target, target);
    }

    private sealed record BingoServer(InMemoryCharacterStore Characters, SessionServices Services);

    // Draws the same value every time.
    private sealed class Drawing(long value) : Random
    {
        public override long NextInt64(long maxValue) => value;
    }
}
