using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OpenTaan.GameServer;
using OpenTaan.GameServer.Accounts;
using OpenTaan.GameServer.Bingo;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Inventories;
using OpenTaan.GameServer.Matches;
using OpenTaan.GameServer.Quests;
using OpenTaan.GameServer.Rooms;
using OpenTaan.GameServer.Sessions;
using OpenTaan.GameServer.Shop;
using OpenTaan.Protocol;
using OpenTaan.Protocol.Bingo;
using OpenTaan.Protocol.Characters;
using OpenTaan.Protocol.Items;
using OpenTaan.Protocol.Lobby;
using OpenTaan.Protocol.Quests;
using OpenTaan.Protocol.Shop;
using static OpenTaan.Tests.GameServer.Playing;
using BingoRewardDef = OpenTaan.Protocol.Bingo.BingoRewardDef;

namespace OpenTaan.Tests.GameServer;

/// <summary>
/// Buying bingo cards, being sent them, filling them, claiming their rewards and throwing them away, through real sessions on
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

    [Fact]
    public async Task ACellFilledSendsTheMaterialsLeftBeforeTheCardAsItIsThen()
    {
        var server = Server();
        await using var player = await ArriveAsync(server.Services, 0, "Kimi", "Rong");
        var rong = player.CharacterIds[1];
        var card = await GiveAsync(server, rong, ExpiringReward);
        var gems = await GiveItemAsync(server, rong, SessionHarness.BingoMaterialId, 5, InventoryKind.Bingo);

        await player.SendAsync(Fill(1, card.CardId, 3, gems));

        var left = await player.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead);
        Assert.Equal((1, InventoryTypeIds.Of(1, InventoryKind.Bingo)), (left.CharacterSlot, left.Inventory.InventoryTypeId));
        Assert.Equal(3, Assert.Single(left.Inventory.Items).Quantity);
        var filled = await player.ReceiveAsync<PrFillBingoCell>(PrFillBingoCell.TryRead);
        Assert.Equal((1, 3, card.CardId), (filled.CharacterSlot, filled.Position, filled.Card!.CardId));
        Assert.Equal([3, 5], filled.Card.Cells.Where(cell => cell.IsFilled).Select(cell => (int)cell.Position));
        Assert.Equal(2, filled.Card.Cells[2].Progress);
        await QuietAsync(player);
    }

    [Fact]
    public async Task ARingNamedByTheLow32BitsOfItsIdFillsItsCell()
    {
        var server = Server();
        await using var player = await ArriveAsync(server.Services, 0, "Kimi");
        var kimi = player.CharacterIds[0];
        var card = await GiveAsync(server, kimi, ExpiringReward);
        var ring = await GiveItemAsync(server, kimi, 510_001, 1, InventoryKind.Items);

        await player.SendAsync(Fill(0, card.CardId, 9, ring) with { MaterialUid = (uint)ring.ItemUid });

        Assert.Empty((await player.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead)).Inventory.Items);
        var cell = (await player.ReceiveAsync<PrFillBingoCell>(PrFillBingoCell.TryRead)).Card!.Cells[8];
        Assert.Equal((true, 1), (cell.IsFilled, cell.Progress));
    }

    [Fact]
    public async Task AFillThatIsNotAsTheServerHasItIsAnsweredWithNoCardAndTakesNothing()
    {
        var server = Server();
        await using var player = await ArriveAsync(server.Services, 0, "Kimi", "Rong");
        var kimi = player.CharacterIds[0];
        var card = await GiveAsync(server, kimi, ExpiringReward);
        var unknown = await GiveAsync(server, kimi, ExpiringReward, cardDefId: 99);
        var gems = await GiveItemAsync(server, kimi, SessionHarness.BingoMaterialId, 5, InventoryKind.Bingo);
        var good = Fill(0, card.CardId, 3, gems);

        PqFillBingoCell[] refused =
        [
            good with { CharacterSlot = 1 },
            good with { CharacterSlot = 2 },
            good with { CardId = 9_999 },
            Fill(0, unknown.CardId, 3, gems),
            good with { CellUid = good.CellUid + 1 },
            Fill(0, card.CardId, 0, gems),
            Fill(0, card.CardId, 5, gems),
            Fill(0, card.CardId, 9, gems),
            Fill(0, card.CardId, 10, gems),
            good with { MaterialItemId = 510_001 },
            good with { InventoryTypeId = InventoryTypeIds.Of(1, InventoryKind.Bingo) },
            good with { InventoryTypeId = InventoryTypeIds.Of(0, InventoryKind.Items) },
            good with { InventoryTypeId = 9_999 },
        ];
        foreach (var request in refused)
        {
            await player.SendAsync(request);
            Assert.Equal(new PrFillBingoCell(request.CharacterSlot, 0, null), await player.ReceiveAsync<PrFillBingoCell>(PrFillBingoCell.TryRead));
        }

        Assert.Equal([gems], await server.Characters.ReadItemsAsync(kimi, Cancel));
        Assert.Equal([card, unknown], await server.Characters.ReadCardsAsync(kimi, Cancel));
    }

    [Theory]
    [InlineData(SessionHarness.BingoMaterialId, InventoryKind.Bingo, null, null, null)]
    [InlineData(520_001u, InventoryKind.Items, null, null, null)]
    [InlineData(520_001u, InventoryKind.Items, 30, null, 30)]
    [InlineData(520_001u, InventoryKind.Items, (int)ushort.MaxValue, null, null)]
    [InlineData(520_001u, InventoryKind.Items, null, 10, 10)]
    public async Task ACompletedCardsItemIsSentBeforeTheAnswerThatNamesIt(uint itemId, InventoryKind into, int? days, int? expiresOnDay, int? expectedDay)
    {
        var now = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var server = Server(time: new FixedTime(now, TimeZoneInfo.Utc));
        await using var player = await ArriveAsync(server.Services, 0, "Kimi", "Rong");
        var rong = player.CharacterIds[1];
        var reward = new BingoRewardDefinition(
            BingoRewardKind.Item, itemId, 1, 2, uint.MaxValue, 5, 6, (ushort?)days, expiresOnDay is { } day ? now.UtcDateTime.AddDays(day) : null);
        var card = await CompletedAsync(server, rong, reward);

        await player.SendAsync(new PqRewardBingoCard(1, card.CardId));

        var given = await player.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead);
        Assert.Equal((1, InventoryTypeIds.Of(1, into)), (given.CharacterSlot, given.Inventory.InventoryTypeId));
        Assert.Equal(new PrRewardBingoCard(1, card.CardId, ClientBingo.RewardOf(reward)), await player.ReceiveAsync<PrRewardBingoCard>(PrRewardBingoCard.TryRead));
        var kept = Assert.Single(await server.Characters.ReadItemsAsync(rong, Cancel)).Details;
        Assert.Equal((itemId, 2, 0, 5, 6), (kept.ItemId, kept.Quantity, kept.Variant1, kept.Variant2, kept.Variant3));

        // Days past the last expiry there can be stop just short of it.
        var expected = days == ushort.MaxValue ? InventoryRules.LastExpiry.AddSeconds(-1) : now.AddDays(expectedDay ?? 0);
        Assert.Equal(days is null && expiresOnDay is null ? null : expected, kept.ExpiresAt);

        // The client then throws the card away itself.
        await player.SendAsync(new PqDeleteBingoCard(1, card.CardId, AfterReward: true));
        Assert.Equal(new PrDeleteBingoCard(1, card.CardId), await player.ReceiveAsync<PrDeleteBingoCard>(PrDeleteBingoCard.TryRead));
    }

    [Fact]
    public async Task ARingACompletedCardGivesIsKeptAndSentWithAbilitiesOfItsOwn()
    {
        var server = Server();
        await using var player = await ArriveAsync(server.Services, 0, "Kimi");
        var kimi = player.CharacterIds[0];
        var card = await CompletedAsync(server, kimi, new BingoRewardDefinition(BingoRewardKind.Item, SessionHarness.RingId, 1, 1, 0, 0, 0));

        await player.SendAsync(new PqRewardBingoCard(0, card.CardId));

        var ring = Assert.Single((await player.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead)).Inventory.Items);
        Assert.Equal((SessionHarness.RingId, 3), (ring.ItemId, ring.Options!.Options.Count));
        Assert.Equal(ring.Options, Assert.Single(await server.Characters.ReadItemsAsync(kimi, Cancel)).Details.Options);
    }

    [Fact]
    public async Task ACompletedCardsGoldAndExperienceAreSentBeforeTheAnswer()
    {
        var server = Server();
        await using var player = await ArriveAsync(server.Services, 0, "Kimi");
        var kimi = player.CharacterIds[0];
        var gold = await CompletedAsync(server, kimi, new BingoRewardDefinition(BingoRewardKind.Gold, 9_000, 1, 0, 0, 0, 0));
        var experience = await CompletedAsync(server, kimi, new BingoRewardDefinition(BingoRewardKind.Experience, 5_000, 1, 0, 0, 0, 0));

        await player.SendAsync(new PqRewardBingoCard(0, gold.CardId));
        Assert.Equal(PcUpdateMoney.GoldOf(0, 14_000), await player.ReceiveAsync<PcUpdateMoney>(PcUpdateMoney.TryRead));
        Assert.NotNull((await player.ReceiveAsync<PrRewardBingoCard>(PrRewardBingoCard.TryRead)).Reward);

        await player.SendAsync(new PqRewardBingoCard(0, experience.CardId));
        var update = await player.ReceiveAsync<PcUpdateExp>(PcUpdateExp.TryRead);
        Assert.NotNull((await player.ReceiveAsync<PrRewardBingoCard>(PrRewardBingoCard.TryRead)).Reward);

        var info = (await server.Characters.FindByIdAsync(kimi, Cancel))!.Info;
        var bar = LevelTable.BarAt(info.Level)!.Value;
        Assert.Equal(new PcUpdateExp(0, info.Level, info.CurrentExperience, bar.Floor, bar.Ceiling), update);
        Assert.True(info.Level > 1);
    }

    [Fact]
    public async Task ALevelReachedWithACardsExperienceIsShownToEveryoneInTheLobby()
    {
        var server = Server();
        await using var player = await ArriveAsync(server.Services, ChannelId, "Kimi");
        var kimi = player.CharacterIds[0];
        await EnterLobbyAsync(player);
        await using var watcher = await ArriveAsync(server.Services, ChannelId, "Rong");
        await EnterListedLobbyAsync(watcher, player);
        var card = await CompletedAsync(server, kimi, new BingoRewardDefinition(BingoRewardKind.Experience, 5_000, 1, 0, 0, 0, 0));

        await player.SendAsync(new PqRewardBingoCard(0, card.CardId));

        var level = (await player.ReceiveAsync<PcUpdateExp>(PcUpdateExp.TryRead)).Level;
        foreach (var seer in new[] { player, watcher })
        {
            Assert.Equal([kimi], (await seer.ReceiveAsync<PcLobbyUpdateUserList>(PcLobbyUpdateUserList.TryRead)).RemovedCharacterIds);
            Assert.Equal([(kimi, level)], (await seer.ReceiveAsync<PcLobbyUpdateUserList>(PcLobbyUpdateUserList.TryRead))
                .Characters.Select(character => (character.CharacterId, character.Level)));
        }

        Assert.NotNull((await player.ReceiveAsync<PrRewardBingoCard>(PrRewardBingoCard.TryRead)).Reward);
        await QuietAsync(player, watcher);
    }

    [Fact]
    public async Task ALevelReachedWithACardsExperienceCountsForTheCharactersQuestsAndOpensOthers()
    {
        var quests = new QuestCatalog(
        [
            new QuestDefinition(31, "Lớn", "Đạt level 2.") { Goals = [new ReachLevelGoal(2)], Rewards = [new GoldReward(1)] },
            new QuestDefinition(32, "Đã lớn", "Từ level 2.") { MinimumLevel = 2, Goals = [new KillGoal(1)], Rewards = [new GoldReward(1)] },
        ],
        ItemTable.None,
        new RoomOptions());
        var server = Server(quests: quests);
        await using var player = await ArriveAsync(server.Services, 0, "Kimi");
        var kimi = player.CharacterIds[0];
        await server.Characters.GiveDueAsync(kimi, quests, new ClientClock(TimeProvider.System), DateTimeOffset.UtcNow, Cancel);
        var small = await CompletedAsync(server, kimi, new BingoRewardDefinition(BingoRewardKind.Experience, 100, 1, 0, 0, 0, 0));
        var large = await CompletedAsync(server, kimi, new BingoRewardDefinition(BingoRewardKind.Experience, 5_000, 1, 0, 0, 0, 0));

        // The same level: nothing to say of the quests.
        await player.SendAsync(new PqRewardBingoCard(0, small.CardId));
        Assert.Equal(1, (await player.ReceiveAsync<PcUpdateExp>(PcUpdateExp.TryRead)).Level);
        await player.ReceiveAsync<PrRewardBingoCard>(PrRewardBingoCard.TryRead);

        await player.SendAsync(new PqRewardBingoCard(0, large.CardId));
        await player.ReceiveAsync<PcUpdateExp>(PcUpdateExp.TryRead);
        await player.ReceiveAsync<PrRewardBingoCard>(PrRewardBingoCard.TryRead);
        Assert.Equal(new QcObjectiveUpdate(0, 31, 0, 1, 0, 0), await player.ReceiveAsync<QcObjectiveUpdate>(QcObjectiveUpdate.TryRead));
        Assert.Equal(new QcComplete(0, 31), await player.ReceiveAsync<QcComplete>(QcComplete.TryRead));
        Assert.Equal(32u, (await player.ReceiveAsync<QcStart>(QcStart.TryRead)).QuestId);
        await QuietAsync(player);
    }

    [Fact]
    public async Task ARewardWaitsItsTurnAmongThePaymentsOfMatches()
    {
        var characters = new InMemoryCharacterStore();
        var payouts = new MatchPayouts(
            characters, Options.Create(SessionHarness.ShippedRewardOptions()), TimeProvider.System, NullLogger<MatchPayouts>.Instance);
        var server = new BingoServer(characters, SessionHarness.Services(
            requireRegistration: false, characterStore: characters, channelOptions: Channels(), payouts: payouts));
        await using var player = await ArriveAsync(server.Services, 0, "Kimi");
        var card = await CompletedAsync(server, player.CharacterIds[0], new BingoRewardDefinition(BingoRewardKind.Gold, 9_000, 1, 0, 0, 0, 0));
        var paid = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var payment = payouts.InProgressOrderAsync(() => new ValueTask<bool>(paid.Task), Cancel).AsTask();

        await player.SendAsync(new PqRewardBingoCard(0, card.CardId));
        var told = player.ReceiveAsync<PcUpdateMoney>(PcUpdateMoney.TryRead);
        await Task.Delay(100, Cancel);

        Assert.False(told.IsCompleted);
        Assert.Equal([card], await characters.ReadCardsAsync(player.CharacterIds[0], Cancel));
        paid.SetResult(true);
        await told;
        Assert.NotNull((await player.ReceiveAsync<PrRewardBingoCard>(PrRewardBingoCard.TryRead)).Reward);
        Assert.True(await payment);
    }

    [Fact]
    public async Task ACardThatGivesNothingYetIsAnsweredWithNoReward()
    {
        var server = Server();
        await using var player = await ArriveAsync(server.Services, 0, "Kimi", "Rong");
        var kimi = player.CharacterIds[0];
        var empty = await GiveAsync(server, kimi, ExpiringReward);
        var complete = await CompletedAsync(server, kimi, ExpiringReward);
        await server.Characters.GrantAsync(kimi,
            [.. Enumerable.Range(0, InventoryCapacity.Of(InventoryKind.Items)).Select(index => new ItemGrant((uint)(530_100 + index), 1, null, null, 0, 0, 0))],
            DateTimeOffset.UtcNow, Cancel);

        foreach (var request in new[] { new PqRewardBingoCard(0, empty.CardId), new(0, complete.CardId), new(1, complete.CardId), new(2, complete.CardId), new(0, 9_999) })
        {
            await player.SendAsync(request);
            Assert.Equal(new PrRewardBingoCard(request.CharacterSlot, request.CardId, null), await player.ReceiveAsync<PrRewardBingoCard>(PrRewardBingoCard.TryRead));
        }

        Assert.Equal([empty, complete], await server.Characters.ReadCardsAsync(kimi, Cancel));
    }

    private static BingoServer Server(
        BingoCatalog? bingo = null, ShopCatalog? shop = null, Random? random = null, TimeProvider? time = null, QuestCatalog? quests = null)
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
            time: time,
            random: random,
            shop: shop,
            bingo: bingo,
            quests: quests);
        return new BingoServer(characters, services);
    }

    // Gives a character a card with a chosen reward, for no gold.
    private static async Task<StoredBingoCard> GiveAsync(
        BingoServer server, uint characterId, BingoRewardDefinition reward, uint cardDefId = SessionHarness.BingoCardId) =>
        (await server.Characters.BuyAsync(
            characterId, new ShopRow(1, ShopCurrency.Gold, 0, [], cardDefId), [], reward, DateTimeOffset.UnixEpoch, Cancel)).Card!;

    // Gives a character an item, and returns the stack.
    private static async Task<StoredItem> GiveItemAsync(BingoServer server, uint characterId, uint itemId, ushort quantity, InventoryKind into) =>
        (await server.Characters.GrantAsync(
            characterId, [new ItemGrant(itemId, quantity, Days: null, WornAs: null, 0, 0, 0, into)], DateTimeOffset.UnixEpoch, Cancel))
        .Items.Single(item => item.Details.ItemId == itemId);

    // A card with every cell of it full, and none of the materials left.
    private static async Task<StoredBingoCard> CompletedAsync(BingoServer server, uint characterId, BingoRewardDefinition reward)
    {
        var card = await GiveAsync(server, characterId, reward);
        foreach (var cell in SessionHarness.TestBingo.Find(SessionHarness.BingoCardId)!.Cells.Where(cell => cell.Kind != BingoCellKind.Free))
        {
            var item = await GiveItemAsync(server, characterId, cell.MaterialItemId, cell.Required, InventoryKind.Items);
            card = (await server.Characters.FillCellAsync(characterId, card.CardId, cell,
                new BingoMaterial(item.ItemUid, InventoryKind.Items, cell.MaterialItemId), DateTimeOffset.UnixEpoch, Cancel))!.Card;
        }

        return card;
    }

    // A fill as the client asks for it, of the cell at a position it counts from 1.
    private static PqFillBingoCell Fill(byte slot, uint cardId, byte position, StoredItem material) => new(
        slot, cardId, ClientBingo.UidOf(cardId, position), position, material.ItemUid,
        InventoryTypeIds.Of(slot, material.Place.Kind), material.Details.ItemId);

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
