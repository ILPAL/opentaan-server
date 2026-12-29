using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Inventories;
using OpenTaan.GameServer.Matches;
using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol;
using OpenTaan.Protocol.Characters;
using OpenTaan.Protocol.Chat;
using OpenTaan.Protocol.Items;
using OpenTaan.Protocol.Lobby;
using OpenTaan.Protocol.Rooms;
using OpenTaan.Protocol.SoulMates;
using static OpenTaan.Tests.GameServer.Playing;

namespace OpenTaan.Tests.GameServer;

/// <summary>
/// The items a selected character owns, through real sessions on loopback sockets: as
/// they are sent, as they expire, and as their owner moves them, throws them away and
/// uses them. Every value is invented.
/// </summary>
public sealed class InventoryFlowTests
{
    // A zone ahead of UTC, so that a time shown in UTC by mistake shows.
    private static readonly TimeZoneInfo Hanoi = TimeZoneInfo.CreateCustomTimeZone("Test +07:00", TimeSpan.FromHours(7), "Test +07:00", "Test +07:00");

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SelectingCharactersSendsEachOneTheItemsItOwnsWithTheirExpiriesOnTheHostsClock()
    {
        var (store, time, services) = Server();
        await using var player = await ArriveAsync(services, 0, "Kimi", "Rong");
        var rong = player.CharacterIds[1];
        var granted = await GrantAsync(store, time, rong,
            Item(510_001, days: 7, wornAs: 2), Item(500_001, quantity: 3), Item(500_002, days: 1),
            new ItemGrant(SessionHarness.BingoMaterialId, 24, null, null, 0, 0, 0, InventoryKind.Bingo));

        await player.SendAsync(new PqSelectCharacter(player.CharacterIds));
        var selected = await player.ReceiveAsync<PrSelectCharacter>(PrSelectCharacter.TryRead);

        // Given at 12:00:01 UTC, which is 19:00:01 in the zone; expiries go to the step after.
        Assert.Equal(
            [Inventory(0, InventoryKind.Items), Inventory(1, InventoryKind.Items, Sent(granted[1], GameDateTime.Never), Sent(granted[2], Shown(16)))],
            selected.ItemInventories);
        Assert.Equal(
            [Inventory(0, InventoryKind.Equipment), Inventory(1, InventoryKind.Equipment, Sent(granted[0], Shown(22)))],
            selected.EquipmentInventories);
        Assert.Equal([Inventory(0, InventoryKind.Bingo), Inventory(1, InventoryKind.Bingo, Sent(granted[3], GameDateTime.Never))], selected.BingoInventories);
    }

    [Fact]
    public async Task TheFirstAskingAfterItemsExpireTakesThemAllAndShowsEveryoneInTheLobbyTheNewLook()
    {
        var (store, time, services) = Server();
        await using var owner = await ArriveAsync(services, ChannelId, "Kimi");
        var kimi = owner.CharacterIds[0];
        var granted = await GrantAsync(store, time, kimi,
            Item(510_001, days: 1, wornAs: 2), Item(500_001, days: 1), Item(500_002, days: 2), Item(500_003));
        await EnterLobbyAsync(owner);
        await using var watcher = await ArriveAsync(services, ChannelId, "Rong");
        var dressed = LookOf(kimi, (await EnterListedLobbyAsync(watcher, owner)).Players);
        Assert.Equal(granted[0].Details.AsPart, dressed.Slots[2]);

        await owner.SendAsync(new PqUpdateExpiredInventory(0, InventoryTypeIds.Of(0, InventoryKind.Equipment)));
        await QuietAsync(owner, watcher);
        time.Advance(TimeSpan.FromDays(1));
        await owner.SendAsync(new PqUpdateExpiredInventory(0, InventoryTypeIds.Of(0, InventoryKind.Equipment)));

        Assert.Equal(
            new PcExpiredItem(0, [new ExpiredItem(510_001, Shown(16)), new ExpiredItem(500_001, Shown(16))]),
            await owner.ReceiveAsync<PcExpiredItem>(PcExpiredItem.TryRead));
        Assert.Equal(new PcUpdateInventory(0, Inventory(0, InventoryKind.Equipment)), await owner.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead));
        Assert.Equal(
            new PcUpdateInventory(0, Inventory(0, InventoryKind.Items, Sent(granted[2], Shown(17)), Sent(granted[3], GameDateTime.Never))),
            await owner.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead));
        foreach (var seer in new[] { owner, watcher })
        {
            Assert.Equal([kimi], (await seer.ReceiveAsync<PcLobbyUpdateUserList>(PcLobbyUpdateUserList.TryRead)).RemovedCharacterIds);
            var added = await seer.ReceiveAsync<PcLobbyUpdateUserList>(PcLobbyUpdateUserList.TryRead);
            Assert.Equal([kimi], added.Characters.Select(character => character.CharacterId));
            Assert.Equal(owner.Appearances, added.Appearances);
        }

        await owner.SendAsync(new PqUpdateExpiredInventory(0, InventoryTypeIds.Of(0, InventoryKind.Items)));
        await QuietAsync(owner, watcher);
        Assert.Equal(granted.Skip(2), await store.ReadItemsAsync(kimi, Cancel));
        await using var latecomer = await ArriveAsync(services, ChannelId, "Maiko");
        Assert.Equal(owner.Appearances[0], LookOf(kimi, (await EnterListedLobbyAsync(latecomer, owner, watcher)).Players));
    }

    [Fact]
    public async Task AskingAboutAnInventoryTheConnectionDoesNotHoldIsNotAnsweredAndTakesNothing()
    {
        var (store, time, services) = Server();
        await using var player = await ArriveAsync(services, 0, "Kimi");
        var granted = await GrantAsync(store, time, player.CharacterIds[0], Item(500_001, days: 1));
        time.Advance(TimeSpan.FromDays(1));

        foreach (var (slot, kind) in new[] { (1, InventoryKind.Items), (0, InventoryKind.Bingo) })
        {
            await player.SendAsync(new PqUpdateExpiredInventory((byte)slot, InventoryTypeIds.Of(slot, kind)));
        }

        await player.SendAsync(new PqUpdateExpiredInventory(0, InventoryTypeIds.Of(1, InventoryKind.Items)));
        await player.SendAsync(new PqUpdateExpiredInventory(0, 0));
        await QuietAsync(player);
        Assert.Equal(granted, await store.ReadItemsAsync(player.CharacterIds[0], Cancel));

        await player.SendAsync(new PqUpdateExpiredInventory(0, InventoryTypeIds.Of(0, InventoryKind.Items)));
        Assert.Equal(new PcExpiredItem(0, [new ExpiredItem(500_001, Shown(16))]), await player.ReceiveAsync<PcExpiredItem>(PcExpiredItem.TryRead));
    }

    [Fact]
    public async Task AWornItemThatExpiresInAWaitingRoomShowsEveryoneInItTheCharactersSlotAgain()
    {
        var (store, time, services) = Server();
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await GrantAsync(store, time, host.CharacterIds[0], Item(510_001, days: 1, wornAs: 5));
        await EnterLobbyAsync(host);
        var room = await CreatedAsync(host);
        await using var guest = await ArriveAsync(services, ChannelId, "Rong");
        await EnterLobbyAsync(guest);
        var entered = await SeatedAsync(guest, room.Room.RoomNumber, host);
        time.Advance(TimeSpan.FromDays(1));

        await host.SendAsync(new PqUpdateExpiredInventory(0, InventoryTypeIds.Of(0, InventoryKind.Equipment)));

        await host.ReceiveAsync<PcExpiredItem>(PcExpiredItem.TryRead);
        Assert.Equal(new PcUpdateInventory(0, Inventory(0, InventoryKind.Equipment)), await host.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead));
        foreach (var (seer, shown) in new[] { (host, room.Slots), (guest, entered.Slots) })
        {
            var seat = shown.Single(slot => slot.Occupant?.CharacterId == host.CharacterIds[0]);
            var seated = seat.Occupant!;
            Assert.NotEqual(host.Appearances[0], seated.Appearance);
            var undressed = new SlotOccupant(
                seated.PlayerId, seated.CharacterId, seated.Name, seated.GuildName, seated.Level, seated.Team, host.Appearances[0], seated.WeaponId, seated.Options);
            Assert.Equal(
                new PcGameSessionUpdateSlot(SlotChange.Seated, new GameSlotInfo(seat.SlotIndex, seat.Status, undressed), string.Empty),
                await seer.ReceiveAsync<PcGameSessionUpdateSlot>(PcGameSessionUpdateSlot.TryRead));
        }

        await QuietAsync(host, guest);
    }

    [Fact]
    public async Task PuttingAnItemOnSwapsItWithTheOneWornAndShowsEveryoneInTheLobbyTheNewLookBeforeTheAnswer()
    {
        var (store, time, services) = Server();
        await using var owner = await ArriveAsync(services, ChannelId, "Kimi");
        var kimi = owner.CharacterIds[0];
        var granted = await GrantAsync(store, time, kimi, Item(510_001, wornAs: 2), Item(500_001), Item(510_002, days: 7));
        var (worn, other, putOn) = (granted[0], granted[1], granted[2]);
        await EnterLobbyAsync(owner);
        await using var watcher = await ArriveAsync(services, ChannelId, "Rong");
        await EnterListedLobbyAsync(watcher, owner);

        await owner.SendAsync(Move(await AccountOfAsync(store, kimi), putOn, worn.Place, worn.Details.ItemId));

        Assert.Equal(
            new PcUpdateInventory(0, Inventory(0, InventoryKind.Equipment, Sent(putOn with { Place = worn.Place }, Shown(22)))),
            await owner.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead));
        Assert.Equal(
            new PcUpdateInventory(0, Inventory(0, InventoryKind.Items, Sent(other, GameDateTime.Never), Sent(worn with { Place = putOn.Place }, GameDateTime.Never))),
            await owner.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead));
        foreach (var seer in new[] { owner, watcher })
        {
            Assert.Equal([kimi], (await seer.ReceiveAsync<PcLobbyUpdateUserList>(PcLobbyUpdateUserList.TryRead)).RemovedCharacterIds);
            var added = await seer.ReceiveAsync<PcLobbyUpdateUserList>(PcLobbyUpdateUserList.TryRead);
            Assert.Equal([kimi], added.Characters.Select(character => character.CharacterId));
            Assert.Equal(putOn.Details.AsPart, Assert.Single(added.Appearances).Slots[2]);
        }

        Assert.Equal(
            new PrMoveInventoryItem(InventoryTypeIds.Of(0, InventoryKind.Items), InventoryTypeIds.Of(0, InventoryKind.Equipment)),
            await owner.ReceiveAsync<PrMoveInventoryItem>(PrMoveInventoryItem.TryRead));
        await QuietAsync(owner, watcher);
        Assert.Equal(
            [putOn with { Place = worn.Place }, other, worn with { Place = putOn.Place }],
            await store.ReadItemsAsync(kimi, Cancel));
    }

    [Fact]
    public async Task MovingAnItemOnThePageSendsThePageAloneAndShowsNoOneElseAnything()
    {
        var (store, time, services) = Server();
        await using var owner = await ArriveAsync(services, ChannelId, "Kimi");
        var kimi = owner.CharacterIds[0];
        var moved = Assert.Single(await GrantAsync(store, time, kimi, Item(500_001, quantity: 4)));
        await EnterLobbyAsync(owner);
        await using var watcher = await ArriveAsync(services, ChannelId, "Rong");
        await EnterListedLobbyAsync(watcher, owner);
        var page = InventoryTypeIds.Of(0, InventoryKind.Items);

        await owner.SendAsync(Move(await AccountOfAsync(store, kimi), moved, new(InventoryKind.Items, 79), 0));

        Assert.Equal(
            new PcUpdateInventory(0, Inventory(0, InventoryKind.Items, Sent(moved with { Place = new(InventoryKind.Items, 79) }, GameDateTime.Never))),
            await owner.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead));
        Assert.Equal(new PrMoveInventoryItem(page, page), await owner.ReceiveAsync<PrMoveInventoryItem>(PrMoveInventoryItem.TryRead));
        await QuietAsync(owner, watcher);
    }

    [Fact]
    public async Task AnItemMovedToWhereItIsIsAnsweredAsMovedWithNothingSent()
    {
        var (store, time, services) = Server();
        await using var owner = await ArriveAsync(services, 0, "Kimi");
        var kimi = owner.CharacterIds[0];
        var worn = Assert.Single(await GrantAsync(store, time, kimi, Item(510_001, wornAs: 2)));
        var equipment = InventoryTypeIds.Of(0, InventoryKind.Equipment);

        await owner.SendAsync(Move(await AccountOfAsync(store, kimi), worn, worn.Place, worn.Details.ItemId));

        Assert.Equal(new PrMoveInventoryItem(equipment, equipment), await owner.ReceiveAsync<PrMoveInventoryItem>(PrMoveInventoryItem.TryRead));
        await QuietAsync(owner);
    }

    [Fact]
    public async Task TakingAnItemOffInAWaitingRoomShowsEveryoneInItTheCharactersSlotAgain()
    {
        var (store, time, services) = Server();
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        var kimi = host.CharacterIds[0];
        var worn = Assert.Single(await GrantAsync(store, time, kimi, Item(510_001, wornAs: 5)));
        await EnterLobbyAsync(host);
        var room = await CreatedAsync(host);
        await using var guest = await ArriveAsync(services, ChannelId, "Rong");
        await EnterLobbyAsync(guest);
        var entered = await SeatedAsync(guest, room.Room.RoomNumber, host);

        await host.SendAsync(Move(await AccountOfAsync(store, kimi), worn, new(InventoryKind.Items, 0), 0));

        Assert.Equal(new PcUpdateInventory(0, Inventory(0, InventoryKind.Equipment)), await host.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead));
        Assert.Equal(
            new PcUpdateInventory(0, Inventory(0, InventoryKind.Items, Sent(worn with { Place = new(InventoryKind.Items, 0) }, GameDateTime.Never))),
            await host.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead));
        foreach (var (seer, shown) in new[] { (host, room.Slots), (guest, entered.Slots) })
        {
            var seat = shown.Single(slot => slot.Occupant?.CharacterId == kimi);
            var seated = seat.Occupant!;
            var undressed = new SlotOccupant(
                seated.PlayerId, seated.CharacterId, seated.Name, seated.GuildName, seated.Level, seated.Team, host.Appearances[0], seated.WeaponId, seated.Options);
            Assert.Equal(
                new PcGameSessionUpdateSlot(SlotChange.Seated, new GameSlotInfo(seat.SlotIndex, seat.Status, undressed), string.Empty),
                await seer.ReceiveAsync<PcGameSessionUpdateSlot>(PcGameSessionUpdateSlot.TryRead));
        }

        Assert.Equal(
            new PrMoveInventoryItem(InventoryTypeIds.Of(0, InventoryKind.Equipment), InventoryTypeIds.Of(0, InventoryKind.Items)),
            await host.ReceiveAsync<PrMoveInventoryItem>(PrMoveInventoryItem.TryRead));
        await QuietAsync(host, guest);
    }

    [Fact]
    public async Task AnItemIsNotWornAsAPartItIsNotMadeForNorTradedForOneAndMovesNothing()
    {
        var (store, time, services) = Server();
        await using var player = await ArriveAsync(services, 0, "Kimi");
        var kimi = player.CharacterIds[0];
        var granted = await GrantAsync(store, time, kimi,
            Item(510_001, wornAs: 2), Item(510_002), Item(SessionHarness.RingId), Item(SessionHarness.RenameItemId), Item(500_001));
        var (worn, hat, ring, letter, unknown) = (granted[0], granted[1], granted[2], granted[3], granted[4]);
        var account = await AccountOfAsync(store, kimi);

        PqMoveInventoryItem[] refused =
        [
            // A hat as the part beside its own, and as the last; then a ring over the hat worn.
            Move(account, hat, new(InventoryKind.Equipment, 3), 0),
            Move(account, hat, new(InventoryKind.Equipment, 15), 0),
            Move(account, ring, worn.Place, worn.Details.ItemId),

            // An item that is not worn at all, and one the table does not have.
            Move(account, letter, new(InventoryKind.Equipment, 0), 0),
            Move(account, unknown, new(InventoryKind.Equipment, 0), 0),

            // The hat worn, taken off to where the ring is, would put the ring on as a hat; and
            // it is no more a hat on another part.
            Move(account, worn, ring.Place, ring.Details.ItemId),
            Move(account, worn, new(InventoryKind.Equipment, 3), 0),
        ];
        foreach (var request in refused)
        {
            await player.SendAsync(request);
            Assert.Equal(new PrMoveInventoryItem(0, 0), await player.ReceiveAsync<PrMoveInventoryItem>(PrMoveInventoryItem.TryRead));
        }

        await QuietAsync(player);
        Assert.Equal(granted, await store.ReadItemsAsync(kimi, Cancel));

        // Taken off to where the other hat is, the two trade places.
        await player.SendAsync(Move(account, worn, hat.Place, hat.Details.ItemId));
        await player.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead);
        await player.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead);
        Assert.NotEqual(new PrMoveInventoryItem(0, 0), await player.ReceiveAsync<PrMoveInventoryItem>(PrMoveInventoryItem.TryRead));
        Assert.Equal((hat with { Place = worn.Place }, worn with { Place = hat.Place }), ((await store.ReadItemsAsync(kimi, Cancel))[0], (await store.ReadItemsAsync(kimi, Cancel))[1]));
    }

    [Fact]
    public async Task AnItemLeftOnAPartItIsNotMadeForCanBeTakenOff()
    {
        var (store, time, services) = Server();
        await using var player = await ArriveAsync(services, 0, "Kimi");
        var kimi = player.CharacterIds[0];
        var worn = Assert.Single(await GrantAsync(store, time, kimi, Item(510_001, wornAs: 5)));

        await player.SendAsync(Move(await AccountOfAsync(store, kimi), worn, new(InventoryKind.Items, 0), 0));

        await player.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead);
        await player.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead);
        Assert.NotEqual(new PrMoveInventoryItem(0, 0), await player.ReceiveAsync<PrMoveInventoryItem>(PrMoveInventoryItem.TryRead));
        Assert.Equal([worn with { Place = new(InventoryKind.Items, 0) }], await store.ReadItemsAsync(kimi, Cancel));
    }

    [Fact]
    public async Task AMoveNotOfACharacterTheConnectionPlaysOrOfItemsNotAsItSeesThemMovesNothingAndIsAnsweredSo()
    {
        var (store, time, services) = Server();
        await using var player = await ArriveAsync(services, 0, "Kimi", "Rong");
        var (kimi, rong) = (player.CharacterIds[0], player.CharacterIds[1]);
        var item = Assert.Single(await GrantAsync(store, time, kimi, Item(500_001)));
        var others = Assert.Single(await GrantAsync(store, time, rong, Item(500_002)));
        var (account, rongs) = (await AccountOfAsync(store, kimi), await AccountOfAsync(store, rong));
        var free = new ItemPlace(InventoryKind.Items, 1);
        var move = Move(account, item, free, 0);

        PqMoveInventoryItem[] refused =
        [
            move with { AccountId = rongs },
            move with { AccountId = 0 },
            move with { FromInventoryTypeId = InventoryTypeIds.Of(1, InventoryKind.Items) },
            move with { ToInventoryTypeId = InventoryTypeIds.Of(1, InventoryKind.Items) },
            move with { FromInventoryTypeId = InventoryTypeIds.Of(2, InventoryKind.Items) },
            move with { ToInventoryTypeId = InventoryTypeIds.Of(0, InventoryKind.Bingo) },
            move with { FromInventoryTypeId = 0, ToInventoryTypeId = 0 },
            move with { ToPosition = 80 },
            move with { FromPosition = 80 },
            move with { ToInventoryTypeId = InventoryTypeIds.Of(0, InventoryKind.Equipment), ToPosition = 16 },
            move with { ItemUid = others.ItemUid },
            move with { ItemId = 500_002 },
            move with { ToPosition = 0, ToItemId = 0 },
            Move(account, others, free, 0),
        ];
        foreach (var request in refused)
        {
            await player.SendAsync(request);
            Assert.Equal(new PrMoveInventoryItem(0, 0), await player.ReceiveAsync<PrMoveInventoryItem>(PrMoveInventoryItem.TryRead));
        }

        await QuietAsync(player);
        Assert.Equal([item], await store.ReadItemsAsync(kimi, Cancel));
        Assert.Equal([others], await store.ReadItemsAsync(rong, Cancel));
        await player.SendAsync(Move(rongs, others, InventoryTypeIds.Of(1, InventoryKind.Items), free, 0));
        await player.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead);
        Assert.Equal(
            new PrMoveInventoryItem(InventoryTypeIds.Of(1, InventoryKind.Items), InventoryTypeIds.Of(1, InventoryKind.Items)),
            await player.ReceiveAsync<PrMoveInventoryItem>(PrMoveInventoryItem.TryRead));
    }

    [Fact]
    public async Task ThrowingAwayAWornItemSendsTheEquipmentAndShowsTheLobbyTheNewLookBeforeTheAnswer()
    {
        var (store, time, services) = Server();
        await using var owner = await ArriveAsync(services, ChannelId, "Kimi");
        var kimi = owner.CharacterIds[0];
        var granted = await GrantAsync(store, time, kimi, Item(510_001, wornAs: 2), Item(530_001, quantity: 12));
        await EnterLobbyAsync(owner);
        await using var watcher = await ArriveAsync(services, ChannelId, "Rong");
        await EnterListedLobbyAsync(watcher, owner);
        var account = await AccountOfAsync(store, kimi);

        await owner.SendAsync(Drop(account, granted[0]));

        Assert.Equal(new PcUpdateInventory(0, Inventory(0, InventoryKind.Equipment)), await owner.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead));
        foreach (var seer in new[] { owner, watcher })
        {
            Assert.Equal([kimi], (await seer.ReceiveAsync<PcLobbyUpdateUserList>(PcLobbyUpdateUserList.TryRead)).RemovedCharacterIds);
            Assert.Equal(owner.Appearances, (await seer.ReceiveAsync<PcLobbyUpdateUserList>(PcLobbyUpdateUserList.TryRead)).Appearances);
        }

        Assert.Equal(new PrDropInventoryItem(), await owner.ReceiveAsync<PrDropInventoryItem>(PrDropInventoryItem.TryRead));
        await owner.SendAsync(Drop(account, granted[1]));
        Assert.Equal(new PcUpdateInventory(0, Inventory(0, InventoryKind.Items)), await owner.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead));
        Assert.Equal(new PrDropInventoryItem(), await owner.ReceiveAsync<PrDropInventoryItem>(PrDropInventoryItem.TryRead));
        await QuietAsync(owner, watcher);
        Assert.Empty(await store.ReadItemsAsync(kimi, Cancel));
    }

    [Fact]
    public async Task ADropNotOfACharacterTheConnectionPlaysOrOfAStackNotAsItSeesItTakesNothingAndIsAnsweredStill()
    {
        var (store, time, services) = Server();
        await using var player = await ArriveAsync(services, 0, "Kimi");
        var kimi = player.CharacterIds[0];
        var item = Assert.Single(await GrantAsync(store, time, kimi, Item(500_001)));
        var drop = Drop(await AccountOfAsync(store, kimi), item);

        PqDropInventoryItem[] refused =
        [
            drop with { AccountId = drop.AccountId + 1 },
            drop with { InventoryTypeId = InventoryTypeIds.Of(1, InventoryKind.Items) },
            drop with { InventoryTypeId = InventoryTypeIds.Of(0, InventoryKind.Bingo) },
            drop with { InventoryTypeId = 0 },
            drop with { Position = 80 },
            drop with { Position = 1 },
            drop with { ItemUid = item.ItemUid + 1 },
            drop with { ItemId = 500_002 },
        ];
        foreach (var request in refused)
        {
            await player.SendAsync(request);
            Assert.Equal(new PrDropInventoryItem(), await player.ReceiveAsync<PrDropInventoryItem>(PrDropInventoryItem.TryRead));
        }

        await QuietAsync(player);
        Assert.Equal([item], await store.ReadItemsAsync(kimi, Cancel));
    }

    [Fact]
    public async Task RenamingInTheLobbyTakesOneOfTheItemShowsEveryoneTheNewNameAndAnswersWithItLast()
    {
        var (store, time, services) = Server();
        await using var owner = await ArriveAsync(services, ChannelId, "Kimi");
        var kimi = owner.CharacterIds[0];
        var granted = await GrantAsync(store, time, kimi, Item(500_001), Item(SessionHarness.RenameItemId, quantity: 2));
        await EnterLobbyAsync(owner);
        await using var watcher = await ArriveAsync(services, ChannelId, "Rong");
        await EnterListedLobbyAsync(watcher, owner);

        await owner.SendAsync(Use(0, granted[1], "Phương"));

        var left = granted[1] with { Details = granted[1].Details with { Quantity = 1 } };
        Assert.Equal(
            new PcUpdateInventory(0, Inventory(0, InventoryKind.Items, Sent(granted[0], GameDateTime.Never), Sent(left, GameDateTime.Never))),
            await owner.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead));
        foreach (var seer in new[] { owner, watcher })
        {
            Assert.Equal([kimi], (await seer.ReceiveAsync<PcLobbyUpdateUserList>(PcLobbyUpdateUserList.TryRead)).RemovedCharacterIds);
            var added = await seer.ReceiveAsync<PcLobbyUpdateUserList>(PcLobbyUpdateUserList.TryRead);
            Assert.Equal(owner.Characters[0] with { Name = "Phương" }, Assert.Single(added.Characters));
            Assert.Equal(owner.Appearances, added.Appearances);
        }

        Assert.Equal(
            new PrUseInventoryItem(0, SessionHarness.RenameItemId, UseItemResult.Used, "Phương"),
            await owner.ReceiveAsync<PrUseInventoryItem>(PrUseInventoryItem.TryRead));
        await QuietAsync(owner, watcher);
        Assert.Equal("Phương", (await store.FindByIdAsync(kimi, Cancel))!.Name);
        Assert.Equal([granted[0], left], await store.ReadItemsAsync(kimi, Cancel));

        // What the player says is said by the new name.
        await owner.SendAsync(new PcChatMsg(new ChatMsg(ChatType.Lobby, owner.PlayerId, uint.MaxValue, "GM", "Xin chào", "Kimi", string.Empty)));
        var said = new PcChatMsg(new ChatMsg(ChatType.Lobby, owner.PlayerId, kimi, string.Empty, "Xin chào", "Phương", string.Empty));
        foreach (var seer in new[] { owner, watcher })
        {
            var heard = await seer.ReceiveAsync<PcChatMsg>(PcChatMsg.TryRead);
            Assert.Equal(said.Message with { SenderPlayerId = heard.Message.SenderPlayerId }, heard.Message);
        }
    }

    [Fact]
    public async Task RenamingInAWaitingRoomShowsEveryoneInItTheCharactersSlotWithTheNewName()
    {
        var (store, time, services) = Server();
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        var kimi = host.CharacterIds[0];
        var card = Assert.Single(await GrantAsync(store, time, kimi, Item(SessionHarness.RenameItemId)));
        await EnterLobbyAsync(host);
        var room = await CreatedAsync(host);
        await using var guest = await ArriveAsync(services, ChannelId, "Rong");
        await EnterLobbyAsync(guest);
        var entered = await SeatedAsync(guest, room.Room.RoomNumber, host);

        await host.SendAsync(Use(0, card, "Phương"));

        Assert.Equal(new PcUpdateInventory(0, Inventory(0, InventoryKind.Items)), await host.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead));
        foreach (var (seer, shown) in new[] { (host, room.Slots), (guest, entered.Slots) })
        {
            var seat = shown.Single(slot => slot.Occupant?.CharacterId == kimi);
            var seated = seat.Occupant!;
            var renamed = new SlotOccupant(
                seated.PlayerId, seated.CharacterId, "Phương", seated.GuildName, seated.Level, seated.Team, seated.Appearance, seated.WeaponId, seated.Options);
            Assert.Equal(
                new PcGameSessionUpdateSlot(SlotChange.Seated, new GameSlotInfo(seat.SlotIndex, seat.Status, renamed), string.Empty),
                await seer.ReceiveAsync<PcGameSessionUpdateSlot>(PcGameSessionUpdateSlot.TryRead));
        }

        Assert.Equal(
            new PrUseInventoryItem(0, SessionHarness.RenameItemId, UseItemResult.Used, "Phương"),
            await host.ReceiveAsync<PrUseInventoryItem>(PrUseInventoryItem.TryRead));
        await QuietAsync(host, guest);
    }

    [Fact]
    public async Task TheSecondAccountsCharacterIsRenamedInItsOwnSlot()
    {
        var (store, time, services) = Server();
        await using var player = await ArriveAsync(services, 0, "Kimi", "Rong");
        var rong = player.CharacterIds[1];
        var card = Assert.Single(await GrantAsync(store, time, rong, Item(SessionHarness.RenameItemId)));

        await player.SendAsync(Use(1, card, "Phương"));

        Assert.Equal(new PcUpdateInventory(1, Inventory(1, InventoryKind.Items)), await player.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead));
        Assert.Equal(
            new PrUseInventoryItem(1, SessionHarness.RenameItemId, UseItemResult.Used, "Phương"),
            await player.ReceiveAsync<PrUseInventoryItem>(PrUseInventoryItem.TryRead));
        await QuietAsync(player);
        Assert.Equal(("Kimi", "Phương"), ((await store.FindByIdAsync(player.CharacterIds[0], Cancel))!.Name, (await store.FindByIdAsync(rong, Cancel))!.Name));
    }

    [Fact]
    public async Task ARenameToANameAnotherCharacterHasOrToTheOneItHasIsAnsweredSoAndKeepsTheItem()
    {
        var (store, time, services) = Server();
        await using var player = await ArriveAsync(services, 0, "Kimi");
        await using var other = await ArriveAsync(services, 0, "Rồng");
        var kimi = player.CharacterIds[0];
        var card = Assert.Single(await GrantAsync(store, time, kimi, Item(SessionHarness.RenameItemId)));

        foreach (var name in new[] { "RỒNG", "Kimi" })
        {
            await player.SendAsync(Use(0, card, name));
            Assert.Equal(
                new PrUseInventoryItem(0, SessionHarness.RenameItemId, UseItemResult.NameTaken, string.Empty),
                await player.ReceiveAsync<PrUseInventoryItem>(PrUseInventoryItem.TryRead));
        }

        await QuietAsync(player, other);
        Assert.Equal("Kimi", (await store.FindByIdAsync(kimi, Cancel))!.Name);
        Assert.Equal([card], await store.ReadItemsAsync(kimi, Cancel));
    }

    [Fact]
    public async Task AUseNotOfACharacterTheConnectionPlaysOrOfAnItemNotUsedOrNotAsSeenOrWithANameTheClientRefusesIsAnsweredAsFailed()
    {
        var (store, time, services) = Server();
        await using var player = await ArriveAsync(services, 0, "Kimi");
        await using var other = await ArriveAsync(services, 0, "Rong");
        var kimi = player.CharacterIds[0];
        var granted = await GrantAsync(store, time, kimi, Item(SessionHarness.RenameItemId), Item(500_001), Item(SessionHarness.RenameItemId, days: 1));
        var others = Assert.Single(await GrantAsync(store, time, other.CharacterIds[0], Item(SessionHarness.RenameItemId)));
        var use = Use(0, granted[0], "Phương");
        time.Advance(TimeSpan.FromDays(1));

        PqUseInventoryItem[] refused =
        [
            use with { CharacterSlot = 1 },
            use with { InventoryTypeId = InventoryTypeIds.Of(1, InventoryKind.Items) },
            use with { CharacterSlot = 1, InventoryTypeId = InventoryTypeIds.Of(1, InventoryKind.Items) },
            use with { InventoryTypeId = InventoryTypeIds.Of(0, InventoryKind.Bingo) },
            use with { InventoryTypeId = 0 },
            use with { InventoryTypeId = InventoryTypeIds.Of(0, InventoryKind.Equipment) },
            use with { ItemUid = others.ItemUid },
            use with { ItemUid = 0 },
            Use(0, granted[1], "Phương"),
            use with { ItemId = 500_001 },
            use with { ItemId = SessionHarness.RenameItemId + 1 },
            Use(0, granted[2], "Phương"),
            use with { Text = string.Empty },
            use with { Text = "Phu" },
            use with { Text = "Phương Phương" },
            use with { Text = "Phươngphươngphương" },
            use with { Text = "Phương!" },
        ];
        foreach (var request in refused)
        {
            await player.SendAsync(request);
            Assert.Equal(
                new PrUseInventoryItem(request.CharacterSlot, request.ItemId, UseItemResult.Failed, string.Empty),
                await player.ReceiveAsync<PrUseInventoryItem>(PrUseInventoryItem.TryRead));
        }

        await QuietAsync(player, other);
        Assert.Equal("Kimi", (await store.FindByIdAsync(kimi, Cancel))!.Name);
        Assert.Equal(granted, await store.ReadItemsAsync(kimi, Cancel));
        Assert.Equal([others], await store.ReadItemsAsync(other.CharacterIds[0], Cancel));

        await player.SendAsync(use);
        await player.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead);
        Assert.Equal(UseItemResult.Used, (await player.ReceiveAsync<PrUseInventoryItem>(PrUseInventoryItem.TryRead)).Result);
    }

    [Fact]
    public async Task AnItemForSoulPointsGivesThemAndTheAnswerIsAllTheClientIsToldOfThem()
    {
        var (store, time, services) = Server();
        await using var owner = await ArriveAsync(services, ChannelId, "Kimi");
        var kimi = owner.CharacterIds[0];
        var card = Assert.Single(await GrantAsync(store, time, kimi, Item(SessionHarness.SoulPointsItemId, quantity: 2)));
        await EnterLobbyAsync(owner);
        await using var watcher = await ArriveAsync(services, ChannelId, "Rong");
        await EnterListedLobbyAsync(watcher, owner);

        // Only a rename has a text, and only its answer has one.
        await owner.SendAsync(Use(0, card, "Phương"));

        var left = card with { Details = card.Details with { Quantity = 1 } };
        Assert.Equal(
            new PcUpdateInventory(0, Inventory(0, InventoryKind.Items, Sent(left, GameDateTime.Never))),
            await owner.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead));
        Assert.Equal(
            new PrUseInventoryItem(0, SessionHarness.SoulPointsItemId, UseItemResult.Used, string.Empty),
            await owner.ReceiveAsync<PrUseInventoryItem>(PrUseInventoryItem.TryRead));

        // The client adds the points itself, so the new number of them would count them twice.
        await QuietAsync(owner, watcher);
        var after = (await store.FindByIdAsync(kimi, Cancel))!;
        Assert.Equal((600u, "Kimi"), (after.Info.SoulPoints, after.Name));
        Assert.Equal([left], await store.ReadItemsAsync(kimi, Cancel));
    }

    [Fact]
    public async Task TheSecondAccountsCharacterIsGivenSoulPointsInItsOwnSlot()
    {
        var (store, time, services) = Server();
        await using var player = await ArriveAsync(services, 0, "Kimi", "Rong");
        var card = Assert.Single(await GrantAsync(store, time, player.CharacterIds[1], Item(SessionHarness.SoulPointsItemId)));

        await player.SendAsync(Use(1, card, string.Empty));

        Assert.Equal(new PcUpdateInventory(1, Inventory(1, InventoryKind.Items)), await player.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead));
        Assert.Equal(
            new PrUseInventoryItem(1, SessionHarness.SoulPointsItemId, UseItemResult.Used, string.Empty),
            await player.ReceiveAsync<PrUseInventoryItem>(PrUseInventoryItem.TryRead));
        Assert.Equal((0u, 600u),
            ((await store.FindByIdAsync(player.CharacterIds[0], Cancel))!.Info.SoulPoints,
            (await store.FindByIdAsync(player.CharacterIds[1], Cancel))!.Info.SoulPoints));
    }

    [Fact]
    public async Task SoulPointsPastTheClientsLimitAreAnsweredSoAndAnItemNotOwnedOrExpiredAsFailedAndNothingChanges()
    {
        var (store, time, services) = Server();
        await using var player = await ArriveAsync(services, 0, "Kimi");
        await using var other = await ArriveAsync(services, 0, "Rong");
        var kimi = player.CharacterIds[0];
        var granted = await GrantAsync(store, time, kimi, Item(SessionHarness.SoulPointsItemId, quantity: 2), Item(SessionHarness.SoulPointsItemId, days: 1));
        var others = Assert.Single(await GrantAsync(store, time, other.CharacterIds[0], Item(SessionHarness.SoulPointsItemId)));
        var used = new UsedItem(granted[0].ItemUid, granted[0].Place.Kind, granted[0].Details.ItemId);
        Assert.Equal(SoulPointsOutcome.Added, (await store.AddSoulPointsAsync(kimi, used, 9_401, time.GetUtcNow(), Cancel)).Outcome);
        var before = await store.ReadItemsAsync(kimi, Cancel);
        time.Advance(TimeSpan.FromDays(1));

        foreach (var (item, result) in new[]
        {
            (granted[0], UseItemResult.SoulPointsFull), (granted[1], UseItemResult.Failed), (others, UseItemResult.Failed),
        })
        {
            await player.SendAsync(Use(0, item, string.Empty));
            Assert.Equal(
                new PrUseInventoryItem(0, SessionHarness.SoulPointsItemId, result, string.Empty),
                await player.ReceiveAsync<PrUseInventoryItem>(PrUseInventoryItem.TryRead));
        }

        await QuietAsync(player, other);
        Assert.Equal(9_401u, (await store.FindByIdAsync(kimi, Cancel))!.Info.SoulPoints);
        Assert.Equal(before, await store.ReadItemsAsync(kimi, Cancel));
    }

    [Fact]
    public async Task AnItemForSoulPointsIsUsedInTheOrderOfWhatMatchesPay()
    {
        var store = new InMemoryCharacterStore();
        var time = new ManualTime();
        var payouts = new MatchPayouts(store, Options.Create(SessionHarness.ShippedRewardOptions()), time, NullLogger<MatchPayouts>.Instance);
        var services = SessionHarness.Services(requireRegistration: false, characterStore: store, channelOptions: Channels(), time: time, payouts: payouts);
        await using var player = await ArriveAsync(services, 0, "Kimi");
        var kimi = player.CharacterIds[0];
        var card = Assert.Single(await GrantAsync(store, time, kimi, Item(SessionHarness.SoulPointsItemId)));
        var kept = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var paying = payouts.InProgressOrderAsync(async () =>
        {
            await kept.Task;
            player.Connection.Session.Send(new PcSoulMateUpdateSoulPoint(kimi, 0));
            return true;
        }, Cancel).AsTask();

        await player.SendAsync(Use(0, card, string.Empty));

        // Long enough for a use that waited for nothing to be answered first.
        await Task.Delay(TimeSpan.FromMilliseconds(200), Cancel);
        kept.SetResult();
        Assert.True(await paying);

        // The number a match leaves comes first, and the client adds the item's to it.
        Assert.Equal(new PcSoulMateUpdateSoulPoint(kimi, 0), await player.ReceiveAsync(PcSoulMateUpdateSoulPoint.TryRead));
        await player.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead);
        Assert.Equal(UseItemResult.Used, (await player.ReceiveAsync<PrUseInventoryItem>(PrUseInventoryItem.TryRead)).Result);
    }

    [Fact]
    public async Task WithATableThatDoesNotSayHowManySoulPointsAnItemGivesItsUseIsAnsweredAsFailed()
    {
        var store = new InMemoryCharacterStore();
        var time = new ManualTime();
        var services = Services(time: time, characters: store,
            items: new ItemTable([new ItemDefinition(SessionHarness.SoulPointsItemId, ItemType.SoulPoints)]));
        await using var player = await ArriveAsync(services, 0, "Kimi");
        var card = Assert.Single(await GrantAsync(store, time, player.CharacterIds[0], Item(SessionHarness.SoulPointsItemId)));

        await player.SendAsync(Use(0, card, string.Empty));

        Assert.Equal(
            new PrUseInventoryItem(0, SessionHarness.SoulPointsItemId, UseItemResult.Failed, string.Empty),
            await player.ReceiveAsync<PrUseInventoryItem>(PrUseInventoryItem.TryRead));
        await QuietAsync(player);
        Assert.Equal([card], await store.ReadItemsAsync(player.CharacterIds[0], Cancel));
    }

    [Fact]
    public async Task WithNoTableOfTheClientsItemsEveryUseIsAnsweredAsFailed()
    {
        var store = new InMemoryCharacterStore();
        var time = new ManualTime();
        var services = Services(time: time, characters: store, items: ItemTable.None);
        await using var player = await ArriveAsync(services, 0, "Kimi");
        var card = Assert.Single(await GrantAsync(store, time, player.CharacterIds[0], Item(SessionHarness.RenameItemId)));

        await player.SendAsync(Use(0, card, "Phương"));

        Assert.Equal(
            new PrUseInventoryItem(0, SessionHarness.RenameItemId, UseItemResult.Failed, string.Empty),
            await player.ReceiveAsync<PrUseInventoryItem>(PrUseInventoryItem.TryRead));
        await QuietAsync(player);
        Assert.Equal([card], await store.ReadItemsAsync(player.CharacterIds[0], Cancel));
    }

    [Fact]
    public async Task ARingWithoutAbilitiesIsGivenThemOnceWhenItsCharacterIsSelectedAndARoomShowsThem()
    {
        var (store, time, services) = Server();
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        var kimi = host.CharacterIds[0];
        await GrantAsync(store, time, kimi, Item(SessionHarness.RingId, wornAs: 14), Item(510_001), Item(SessionHarness.RingId));

        await host.SendAsync(new PqSelectCharacter(host.CharacterIds));
        var selected = await host.ReceiveAsync<PrSelectCharacter>(PrSelectCharacter.TryRead);
        await host.SendAsync(new PqSelectCharacter(host.CharacterIds));
        var again = await host.ReceiveAsync<PrSelectCharacter>(PrSelectCharacter.TryRead);

        var worn = Assert.Single(selected.EquipmentInventories[0].Items).Options!;
        Assert.Equal(3, worn.Options.Count);
        Assert.Equal([false, true], selected.ItemInventories[0].Items.Select(item => item.Options is not null));
        Assert.Equal(selected.EquipmentInventories, again.EquipmentInventories);
        Assert.Equal(selected.ItemInventories, again.ItemInventories);
        var kept = await store.ReadItemsAsync(kimi, Cancel);
        Assert.Equal(worn, kept[0].Details.Options);

        await MoveAsync(host, ChannelId);
        await EnterLobbyAsync(host);
        var room = await CreatedAsync(host);
        Assert.Equal(worn, room.Slots.Single(slot => slot.Occupant is not null).Occupant!.Options);

        await host.SendAsync(Move(await AccountOfAsync(store, kimi), kept[0], new ItemPlace(InventoryKind.Items, 5), 0));
        var off = await host.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead);
        Assert.Empty(off.Inventory.Items);
        var page = await host.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead);
        Assert.Equal(worn, page.Inventory.Items.Single(item => item.Position == 5).Options);
        Assert.Equal(OptionList.Empty, (await host.ReceiveAsync<PcGameSessionUpdateSlot>(PcGameSessionUpdateSlot.TryRead)).Slot.Occupant!.Options);
    }

    // The clock starts at 12:00:01.5 UTC on 15 January 2026, a moment between two steps.
    private static (InMemoryCharacterStore Store, ManualTime Time, SessionServices Services) Server()
    {
        var store = new InMemoryCharacterStore();
        var time = new ManualTime { Zone = Hanoi };
        time.Advance(TimeSpan.FromMilliseconds(1_500));
        return (store, time, Services(time: time, characters: store));
    }

    // A use of an item of the character in slot, as its client asks for it from the items page.
    private static PqUseInventoryItem Use(byte slot, StoredItem item, string text) =>
        new(slot, item.ItemUid, item.Details.ItemId, InventoryTypeIds.Of(slot, InventoryKind.Items), text);

    private static async Task<IReadOnlyList<StoredItem>> GrantAsync(IInventoryStore store, ManualTime time, uint characterId, params ItemGrant[] grants)
    {
        var granted = await store.GrantAsync(characterId, grants, time.GetUtcNow(), Cancel);
        Assert.Equal(GrantOutcome.Granted, granted.Outcome);
        return granted.Items;
    }

    private static async Task<uint> AccountOfAsync(ICharacterStore store, uint characterId) =>
        (await store.FindByIdAsync(characterId, Cancel))!.AccountId;

    // A move of an item of the character in slot 0, as its client asks for it.
    private static PqMoveInventoryItem Move(uint accountId, StoredItem item, ItemPlace destination, uint destinationItemId) =>
        Move(accountId, item, InventoryTypeIds.Of(0, item.Place.Kind), destination, destinationItemId) with
        {
            ToInventoryTypeId = InventoryTypeIds.Of(0, destination.Kind),
        };

    private static PqMoveInventoryItem Move(uint accountId, StoredItem item, uint pageTypeId, ItemPlace destination, uint destinationItemId) =>
        new(accountId, pageTypeId, item.ItemUid, item.Place.Position, item.Details.ItemId, pageTypeId, destination.Position, destinationItemId);

    // A drop of a stack of the character in slot 0, as its client asks for it.
    private static PqDropInventoryItem Drop(uint accountId, StoredItem item) =>
        new(accountId, item.ItemUid, InventoryTypeIds.Of(0, item.Place.Kind), item.Place.Position, item.Details.ItemId);

    private static CharacterAppear LookOf(uint characterId, PcLobbyInitUserList listed) =>
        listed.Appearances[listed.Characters.Select(character => character.CharacterId).ToList().IndexOf(characterId)];

    private static ItemGrant Item(uint itemId, ushort quantity = 1, ushort? days = null, byte? wornAs = null) =>
        new(itemId, quantity, days, wornAs, (ushort)(itemId % 9), 2, 3);

    private static Inventory Inventory(int slot, InventoryKind kind, params InventoryItem[] items) =>
        new(InventoryTypeIds.Of(slot, kind), 0, 0, items);

    private static InventoryItem Sent(StoredItem item, GameDateTime expiresAt) => new(
        item.ItemUid, item.Place.Position, item.Details.ItemId, item.Details.Quantity, 0, expiresAt,
        item.Details.Variant1, item.Details.Variant2, item.Details.Variant3, item.Details.Options);

    // 19:00:04 on a day of January 2026 in the zone: the step after an item given at the
    // clock's start, some whole days later, expires.
    private static GameDateTime Shown(int day) =>
        GameDateTime.FromDateTime(new DateTime(2026, 1, day, 19, 0, 4, DateTimeKind.Unspecified));
}
