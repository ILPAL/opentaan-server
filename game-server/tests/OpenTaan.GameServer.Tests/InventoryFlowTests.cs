using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Inventories;
using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol;
using OpenTaan.Protocol.Characters;
using OpenTaan.Protocol.Items;
using OpenTaan.Protocol.Lobby;
using OpenTaan.Protocol.Rooms;
using static OpenTaan.Tests.GameServer.Playing;

namespace OpenTaan.Tests.GameServer;

/// <summary>
/// The items a selected character owns, through real sessions on loopback sockets: as
/// they are sent, and as they expire. Every value is invented.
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
            Item(510_001, days: 7, wornAs: 2), Item(500_001, quantity: 3), Item(500_002, days: 1));

        await player.SendAsync(new PqSelectCharacter(player.CharacterIds));
        var selected = await player.ReceiveAsync<PrSelectCharacter>(PrSelectCharacter.TryRead);

        // Given at 12:00:01 UTC, which is 19:00:01 in the zone; expiries go to the step after.
        Assert.Equal(
            [Inventory(0, InventoryKind.Items), Inventory(1, InventoryKind.Items, Sent(granted[1], GameDateTime.Never), Sent(granted[2], Shown(16)))],
            selected.ItemInventories);
        Assert.Equal(
            [Inventory(0, InventoryKind.Equipment), Inventory(1, InventoryKind.Equipment, Sent(granted[0], Shown(22)))],
            selected.EquipmentInventories);
        Assert.Equal([Inventory(0, InventoryKind.Bingo), Inventory(1, InventoryKind.Bingo)], selected.BingoInventories);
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
                seated.PlayerId, seated.CharacterId, seated.Name, seated.GuildName, seated.Level, seated.Team, host.Appearances[0], seated.WeaponId);
            Assert.Equal(
                new PcGameSessionUpdateSlot(SlotChange.Seated, new GameSlotInfo(seat.SlotIndex, seat.Status, undressed), string.Empty),
                await seer.ReceiveAsync<PcGameSessionUpdateSlot>(PcGameSessionUpdateSlot.TryRead));
        }

        await QuietAsync(host, guest);
    }

    // The clock starts at 12:00:01.5 UTC on 15 January 2026, a moment between two steps.
    private static (InMemoryCharacterStore Store, ManualTime Time, SessionServices Services) Server()
    {
        var store = new InMemoryCharacterStore();
        var time = new ManualTime { Zone = Hanoi };
        time.Advance(TimeSpan.FromMilliseconds(1_500));
        return (store, time, Services(time: time, characters: store));
    }

    private static async Task<IReadOnlyList<StoredItem>> GrantAsync(IInventoryStore store, ManualTime time, uint characterId, params ItemGrant[] grants)
    {
        var granted = await store.GrantAsync(characterId, grants, time.GetUtcNow(), Cancel);
        Assert.Equal(GrantOutcome.Granted, granted.Outcome);
        return granted.Items;
    }

    private static CharacterAppear LookOf(uint characterId, PcLobbyInitUserList listed) =>
        listed.Appearances[listed.Characters.Select(character => character.CharacterId).ToList().IndexOf(characterId)];

    private static ItemGrant Item(uint itemId, ushort quantity = 1, ushort? days = null, byte? wornAs = null) =>
        new(itemId, quantity, days, wornAs, (ushort)(itemId % 9), 2, 3);

    private static Inventory Inventory(int slot, InventoryKind kind, params InventoryItem[] items) =>
        new(InventoryTypeIds.Of(slot, kind), 0, 0, items);

    private static InventoryItem Sent(StoredItem item, GameDateTime expiresAt) => new(
        item.ItemUid, item.Place.Position, item.Details.ItemId, item.Details.Quantity, 0, expiresAt,
        item.Details.Variant1, item.Details.Variant2, item.Details.Variant3);

    // 19:00:04 on a day of January 2026 in the zone: the step after an item given at the
    // clock's start, some whole days later, expires.
    private static GameDateTime Shown(int day) =>
        GameDateTime.FromDateTime(new DateTime(2026, 1, day, 19, 0, 4, DateTimeKind.Unspecified));
}
