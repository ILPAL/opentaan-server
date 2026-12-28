using OpenTaan.GameServer.Accounts;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Inventories;
using OpenTaan.GameServer.Matches;
using OpenTaan.Protocol.Items;
using OpenTaan.Protocol.Matches;
using OpenTaan.Protocol.Rooms;
using static OpenTaan.Tests.GameServer.Matching;
using static OpenTaan.Tests.GameServer.Playing;

namespace OpenTaan.Tests.GameServer;

/// <summary>
/// What wearing a set of clothes gives, through real sessions on loopback sockets: what
/// everyone in a room is told a character has, and what it starts a match with. Every value
/// is invented.
/// </summary>
public sealed class SetBonusFlowTests
{
    private const uint Hat = 512_001;
    private const uint Glasses = 514_001;
    private const uint Clothes = 518_001;

    private static readonly ItemTable Items = new(
    [
        new ItemDefinition(Hat, (ItemType)12, Category: ItemCategory.Normal),
        new ItemDefinition(Glasses, (ItemType)14, Category: ItemCategory.Normal),
        new ItemDefinition(Clothes, ItemType.Clothes, Category: ItemCategory.Normal),
        new ItemDefinition(SessionHarness.RingId, (ItemType)25, Category: (ItemCategory)3),
    ]);

    // One piece makes its wearer walk further, two give health, and three fill some of the gauge.
    private static readonly SetBonuses Sets = new(
        [new OptionSetDefinition(ItemCategory.Normal, [new OptionSetBonus(2, 150), new OptionSetBonus(AbilityTypes.Health, 35), new OptionSetBonus(AbilityTypes.SpecialGauge, 15)])],
        Items);

    private static readonly ItemOption Walk = new(2, 150);
    private static readonly ItemOption Health = new(AbilityTypes.Health, 35);
    private static readonly ItemOption Gauge = new(AbilityTypes.SpecialGauge, 15);
    private static readonly ItemOption Reach = new(7, 12.5f);

    private readonly InMemoryCharacterStore _characters = new(new InMemoryAccountStore(0)) { ItemTable = Items };
    private readonly ManualTime _time = new();

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task EveryoneInTheRoomIsSentTheSetsBonusesBeforeTheItemsOwnAbilitiesAsTheClothesChange()
    {
        var services = Services(time: _time, characters: _characters, items: Items, setBonuses: Sets);
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var enemy = await ArriveAsync(services, ChannelId, "Rồng");
        var hat = (await WearAsync(host, Hat, Glasses, SessionHarness.RingId))[0];
        await WearAsync(enemy, Clothes);

        var created = await CreatedAsync(host);
        var entered = await SeatedAsync(enemy, created.Room.RoomNumber, host);

        Assert.Equal(new OptionList([Walk, Health, Reach]), created.Slots[0].Occupant!.Options);
        Assert.Equal(new OptionList([Walk, Health, Reach]), entered.Slots[0].Occupant!.Options);
        Assert.Equal(new OptionList([Walk]), entered.Slots[2].Occupant!.Options);

        // One piece less no longer gives health.
        var account = (await _characters.FindByIdAsync(host.CharacterIds[0], Cancel))!.AccountId;
        await host.SendAsync(new PqMoveInventoryItem(
            account, InventoryTypeIds.Of(0, InventoryKind.Equipment), hat.ItemUid, hat.Place.Position, Hat, InventoryTypeIds.Of(0, InventoryKind.Items), 0, 0));
        await host.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead);
        await host.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead);
        foreach (var player in new[] { host, enemy })
        {
            var told = await player.ReceiveAsync<PcGameSessionUpdateSlot>(PcGameSessionUpdateSlot.TryRead);
            Assert.Equal(new OptionList([Walk, Reach]), told.Slot.Occupant!.Options);
        }

        await host.ReceiveAsync<PrMoveInventoryItem>(PrMoveInventoryItem.TryRead);
        await QuietAsync(host, enemy);
    }

    [Fact]
    public async Task AMatchBetweenTeamsStartsAWearerWithItsHealthAndGaugeAndTheOthersWithoutAndTheFirstTurnGivesNoMore()
    {
        var services = Services(time: _time, characters: _characters, items: Items, setBonuses: Sets);
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var enemy = await ArriveAsync(services, ChannelId, "Rồng");
        await WearAsync(host, Hat, Glasses, Clothes);
        await WearAsync(enemy, Hat);
        await TeamRoomAsync(host, enemy);

        var start = await StartedAsync(host, host, enemy);

        Assert.Equal([(1035u, 1035u, (ushort)15), (1000u, 1000u, (ushort)0)], start.Players.Select(player => (player.Hp, player.MaxHp, player.StartingAmmo)));

        // The first turn is as in any match: what it adds to the gauge is no more for a wearer.
        await host.SendAsync(Loading(0));
        await enemy.SendAsync(Loading(2));
        await TeamTurnToldAsync(0, host, enemy);
        await QuietAsync(host, enemy);
    }

    [Fact]
    public async Task AMissionStartsAWearerWithItsHealthAndGaugeToo()
    {
        var services = Services(time: _time, characters: _characters, items: Items, setBonuses: Sets);
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var ally = await ArriveAsync(services, ChannelId, "Rồng");
        await WearAsync(ally, Hat, Glasses, Clothes);
        await MissionRoomAsync(host, ally);

        var start = await StartedAsync(host, host, ally);

        Assert.Equal([(1000u, 1000u, (ushort)0), (1035u, 1035u, (ushort)15)], start.Players.Select(player => (player.Hp, player.MaxHp, player.StartingAmmo)));
        await QuietAsync(host, ally);
    }

    [Fact]
    public async Task ClothesAndRingsWornAsPartsTheyAreNotMadeForGiveNothing()
    {
        var services = Services(time: _time, characters: _characters, items: Items, setBonuses: Sets);
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var enemy = await ArriveAsync(services, ChannelId, "Rồng");
        await _characters.GrantAsync(
            host.CharacterIds[0],
            [
                new ItemGrant(Hat, 1, Days: null, WornAs: 2, 0, 0, 0),
                new ItemGrant(Hat, 1, Days: null, WornAs: 3, 0, 0, 0),
                new ItemGrant(SessionHarness.RingId, 1, Days: null, WornAs: 13, 0, 0, 0) { Options = new OptionList([Reach]) },
            ],
            _time.GetUtcNow(),
            Cancel);

        var created = await CreatedAsync(host);
        await SeatedAsync(enemy, created.Room.RoomNumber, host);

        // The one hat on the head counts, and gives no health by itself.
        Assert.Equal(new OptionList([Walk]), created.Slots[0].Occupant!.Options);
    }

    [Theory]
    [InlineData(35.9f, 15.9f, 1035u, 15)]
    [InlineData(-35f, -15f, 1000u, 0)]
    [InlineData(0.9f, 0.9f, 1000u, 0)]
    [InlineData(1f, 100f, 1001u, 100)]
    [InlineData(float.MaxValue, float.MaxValue, uint.MaxValue, 100)]
    public void AStartIsRaisedByWholeNumbersUpToAFullGaugeAndNeverLowered(float health, float gauge, uint expectedHealth, int expectedGauge)
    {
        var abilities = new OptionList([new ItemOption(AbilityTypes.SpecialGauge, gauge), new ItemOption(AbilityTypes.Health, health), new ItemOption(AbilityTypes.Health, 500)]);

        var start = MatchRules.StartOf(slot: 0, MatchRules.CommonStart, weaponId: 0, abilities, new MatchOptions());

        Assert.Equal((expectedHealth, expectedHealth, (ushort)expectedGauge), (start.Hp, start.MaxHp, start.StartingAmmo));
        Assert.Equal((ushort)100, start.MaxAmmo);
    }

    // Dresses a player's first character in these items, each worn as the part it is made for.
    private async Task<IReadOnlyList<StoredItem>> WearAsync(Player player, params uint[] items)
    {
        var granted = await _characters.GrantAsync(
            player.CharacterIds[0],
            [
                .. items.Select(item => new ItemGrant(item, 1, Days: null, WornAs: (byte)(item switch { Hat => 2, Glasses => 4, Clothes => 8, _ => 14 }), 0, 0, 0)
                {
                    Options = item == SessionHarness.RingId ? new OptionList([Reach]) : null,
                }),
            ],
            _time.GetUtcNow(),
            Cancel);
        return [.. granted.Items.Where(item => item.Place.Kind == InventoryKind.Equipment)];
    }
}
