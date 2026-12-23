using OpenTaan.Protocol;
using OpenTaan.Protocol.Characters;
using OpenTaan.Protocol.Items;

namespace OpenTaan.Tests.Protocol;

/// <summary>
/// A character's inventories and the requests that change them: an inventory sent whole,
/// the items that have expired, an item moved, thrown away or used. Every value here is
/// invented, each field's bytes unlike its neighbours', and every expected body is
/// written out by hand from the client's layout.
/// </summary>
public sealed class InventoryCodecTests
{
    private static readonly InventoryItem Hat = new(0x0102030405060708, 0x09, 0x0A0B0C0D, 0x0E0F, 0x10, new GameDateTime(0x1112_1314), 0x1516, 0x1718, 0x191A);

    private static readonly InventoryItem Potion = new(0x2122232425262728, 0x29, 0x2A2B2C2D, 0x2E2F, 0x30, GameDateTime.Never, 0x3132, 0x3334, 0x3536);

    private static readonly Inventory Bag = new(0x41424344, 0x45, 0x46, [Hat, Potion]);

    [Fact]
    public void AnInventoryIsItsTypeTwoBytesThenItsItemsEachInlineAndEndingInAClearedOptionFlag()
    {
        var update = new PcUpdateInventory(0x01, Bag);
        byte[] expected = [.. Encoded.UInt32(PcUpdateInventory.RegistryId), 0x01, .. BagBytes()];

        Assert.Equal(expected, Encoded.Bytes(update.Write));
        Assert.Equal(update, PcUpdateInventory.TryRead(expected).Packet);
    }

    [Fact]
    public void ASelectionCarriesEachInventoryWithItsItems()
    {
        var answer = new PrSelectCharacter([], [Bag], [], [], [], []);
        byte[] expected =
        [
            .. Encoded.UInt32(PrSelectCharacter.RegistryId),
            .. Encoded.UInt32(0),
            .. Encoded.UInt32(1), .. BagBytes(),
            .. Encoded.UInt32(0),
            .. Encoded.UInt32(0),
            .. Encoded.UInt32(0),
            .. Encoded.UInt32(0),
        ];

        Assert.Equal(expected, Encoded.Bytes(answer.Write));
        Assert.Equal(Bag, Assert.Single(PrSelectCharacter.TryRead(expected).Packet!.ItemInventories));
    }

    [Fact]
    public void InventoriesAreEqualOnlyForTheSameFieldsAndTheSameItemsInTheSameOrder()
    {
        Inventory Of(params InventoryItem[] items) => new(0x41424344, 0x45, 0x46, items);
        var bag = Of(Hat, Potion);

        Assert.Equal(bag, Of(Hat, Potion));
        Assert.Equal(bag.GetHashCode(), Of(Hat, Potion).GetHashCode());
        Assert.NotEqual(bag, Of(Potion, Hat));
        Assert.NotEqual(bag, Of(Hat));
        Assert.NotEqual(bag, Of(Hat, Potion with { Quantity = 1 }));
        Assert.NotEqual(bag, bag with { InventoryTypeId = 0 });
        Assert.NotEqual(bag, bag with { Category = 0 });
        Assert.NotEqual(bag, bag with { SlotType = 0 });
    }

    [Fact]
    public void AnItemCarriesItsOwnOptionsBehindASetFlag()
    {
        var update = new PcUpdateInventory(0x01, new Inventory(0x41424344, 0x45, 0x46, [Hat with { Options = ItemSamples.Options }, Potion]));
        byte[] expected = UpdateBytes(ItemSamples.OptionsBytes);

        Assert.Equal(expected, Encoded.Bytes(update.Write));
        Assert.Equal(update, PcUpdateInventory.TryRead(expected).Packet);
    }

    [Fact]
    public void AnItemWithAnEmptyOptionListIsNotOneWithoutAList()
    {
        byte[] body = UpdateBytes([.. Encoded.UInt32(OptionList.RegistryId), .. Encoded.UInt32(0)]);

        Assert.Equal(OptionList.Empty, PcUpdateInventory.TryRead(body).Packet!.Inventory.Items[0].Options);
        Assert.NotEqual(Hat, Hat with { Options = OptionList.Empty });
    }

    [Theory]
    [InlineData("IoBonus", 99, 0x01, PacketError.WrongRegistryId)]
    [InlineData("IoAbility", 100, 0x00, PacketError.WrongRegistryId)]
    [InlineData("IoAbility", 99, 0x01, PacketError.UnexpectedValue)]
    [InlineData("IoBonus", 100, 0x00, PacketError.UnexpectedValue)]
    [InlineData("IoAbility", 99, 0x00, PacketError.None)]
    [InlineData("IoBonus", 100, 0x01, PacketError.None)]
    public void AnOptionIsReadOnlyAsTheClassItsTypeBelongsTo(string wireName, byte type, byte mark, PacketError expected)
    {
        byte[] body = UpdateBytes(
        [
            .. Encoded.UInt32(OptionList.RegistryId), .. Encoded.UInt32(1),
            .. Encoded.UInt32(RegistryIds.Of(wireName)), type, mark, .. Encoded.Single(1.5f),
        ]);

        Assert.Equal(expected, PcUpdateInventory.TryRead(body).Error);
    }

    [Fact]
    public void AnOptionCountTheBodyCannotHoldIsRefused()
    {
        byte[] body = UpdateBytes([.. Encoded.UInt32(OptionList.RegistryId), .. Encoded.UInt32(uint.MaxValue)]);

        Assert.Equal(PacketError.CountOutOfRange, PcUpdateInventory.TryRead(body).Error);
    }

    [Fact]
    public void OptionListsAreEqualOnlyForTheSameOptionsInTheSameOrder()
    {
        var strong = new ItemOption(32, 12f);
        var weak = new ItemOption(32, 3f);

        Assert.Equal(new OptionList([strong, weak]), new OptionList([strong, weak]));
        Assert.Equal(new OptionList([strong, weak]).GetHashCode(), new OptionList([strong, weak]).GetHashCode());
        Assert.NotEqual(new OptionList([strong, weak]), new OptionList([weak, strong]));
        Assert.NotEqual(new OptionList([strong]), OptionList.Empty);
    }

    [Fact]
    public void AnItemWhoseExpiryHasATimeOfDayPastTheEndOfItsDayIsRefused()
    {
        var body = Encoded.Bytes(new PcUpdateInventory(0x01, new Inventory(0x41424344, 0x45, 0x46, [Hat])).Write);
        var expiry = body.Length - (sizeof(uint) + (3 * sizeof(ushort)) + sizeof(byte));
        Encoded.UInt32(21_600u << 16).CopyTo(body, expiry);

        Assert.Equal(PacketError.UnexpectedValue, PcUpdateInventory.TryRead(body).Error);
    }

    [Fact]
    public void AnItemCountLargerThanTheBodyIsRefusedBeforeAnythingIsRead()
    {
        byte[] body =
        [
            .. Encoded.UInt32(PcUpdateInventory.RegistryId), 0x01,
            .. Encoded.UInt32(Inventory.RegistryId), .. Encoded.UInt32(0x41424344), 0x45, 0x46,
            .. Encoded.UInt32(3), .. HatBytes(), .. HatBytes(),
        ];

        Assert.Equal(PacketError.CountOutOfRange, PcUpdateInventory.TryRead(body).Error);
    }

    [Fact]
    public void TheExpiryRequestIsTheSlotThenTheInventory()
    {
        var request = new PqUpdateExpiredInventory(0x01, 0x02030405);
        byte[] expected = [.. Encoded.UInt32(PqUpdateExpiredInventory.RegistryId), 0x01, .. Encoded.UInt32(0x02030405)];

        Assert.Equal(expected, Encoded.Bytes(request.Write));
        Assert.Equal(request, PqUpdateExpiredInventory.TryRead(expected).Packet);
    }

    [Fact]
    public void TheExpiredItemsAreTheSlotThenEveryItemsIdThenEveryItemsDate()
    {
        var expired = new PcExpiredItem(0x01, [new ExpiredItem(0x02030405, new GameDateTime(0x0607_0809)), new ExpiredItem(0x0A0B0C0D, new GameDateTime(0x0E0F_1011))]);
        byte[] expected =
        [
            .. Encoded.UInt32(PcExpiredItem.RegistryId), 0x01,
            .. Encoded.UInt32(2), .. Encoded.UInt32(0x02030405), .. Encoded.UInt32(0x0A0B0C0D),
            .. Encoded.UInt32(2), .. Encoded.UInt32(0x0607_0809), .. Encoded.UInt32(0x0E0F_1011),
        ];

        Assert.Equal(expected, Encoded.Bytes(expired.Write));
        Assert.Equal(expired, PcExpiredItem.TryRead(expected).Packet);
    }

    [Fact]
    public void NothingExpiredIsTwoEmptyLists()
    {
        var none = new PcExpiredItem(0x01, []);
        byte[] expected = [.. Encoded.UInt32(PcExpiredItem.RegistryId), 0x01, .. Encoded.UInt32(0), .. Encoded.UInt32(0)];

        Assert.Equal(expected, Encoded.Bytes(none.Write));
        Assert.Equal(none, PcExpiredItem.TryRead(expected).Packet);
    }

    [Fact]
    public void IdsAndDatesOfDifferentCountsPairNoItemsAndAreRefused()
    {
        byte[] body =
        [
            .. Encoded.UInt32(PcExpiredItem.RegistryId), 0x01,
            .. Encoded.UInt32(2), .. Encoded.UInt32(0x02030405), .. Encoded.UInt32(0x0A0B0C0D),
            .. Encoded.UInt32(1), .. Encoded.UInt32(0x0607_0809),
        ];

        Assert.Equal(PacketError.UnexpectedValue, PcExpiredItem.TryRead(body).Error);
    }

    [Fact]
    public void ExpiredItemListsAreEqualOnlyForTheSameSlotAndTheSameItemsInTheSameOrder()
    {
        var first = new ExpiredItem(0x02030405, new GameDateTime(0x0607_0809));
        var second = new ExpiredItem(0x0A0B0C0D, GameDateTime.Never);
        var expired = new PcExpiredItem(0x01, [first, second]);

        Assert.Equal(expired, new PcExpiredItem(0x01, [first, second]));
        Assert.Equal(expired.GetHashCode(), new PcExpiredItem(0x01, [first, second]).GetHashCode());
        Assert.NotEqual(expired, new PcExpiredItem(0x00, [first, second]));
        Assert.NotEqual(expired, new PcExpiredItem(0x01, [second, first]));
        Assert.NotEqual(expired, new PcExpiredItem(0x01, [first]));
    }

    [Fact]
    public void AMoveIsTheAccountTheItemWhereItIsAndWhatThenWhereItGoesAndWhatIsThere()
    {
        var move = new PqMoveInventoryItem(0x01020304, 0x05060708, 0x090A0B0C0D0E0F10, 0x11, 0x12131415, 0x16171819, 0x1A, 0x1B1C1D1E);
        byte[] expected =
        [
            .. Encoded.UInt32(PqMoveInventoryItem.RegistryId),
            .. Encoded.UInt32(0x01020304),
            .. Encoded.UInt32(0x05060708),
            .. Encoded.UInt64(0x090A0B0C0D0E0F10),
            0x11,
            .. Encoded.UInt32(0x12131415),
            .. Encoded.UInt32(0x16171819),
            0x1A,
            .. Encoded.UInt32(0x1B1C1D1E),
        ];

        Assert.Equal(expected, Encoded.Bytes(move.Write));
        Assert.Equal(move, PqMoveInventoryItem.TryRead(expected).Packet);
    }

    [Fact]
    public void AMoveIsAnsweredWithTheInventoriesItWasFromAndTo()
    {
        var answer = new PrMoveInventoryItem(0x01020304, 0x05060708);
        byte[] expected = [.. Encoded.UInt32(PrMoveInventoryItem.RegistryId), .. Encoded.UInt32(0x01020304), .. Encoded.UInt32(0x05060708)];

        Assert.Equal(expected, Encoded.Bytes(answer.Write));
        Assert.Equal(answer, PrMoveInventoryItem.TryRead(expected).Packet);
    }

    [Fact]
    public void ADropIsTheAccountTheItemItsInventoryWhereItIsAndWhatAndIsAnsweredWithTheIdAlone()
    {
        var drop = new PqDropInventoryItem(0x01020304, 0x05060708090A0B0C, 0x0D0E0F10, 0x11, 0x12131415);
        byte[] expected =
        [
            .. Encoded.UInt32(PqDropInventoryItem.RegistryId),
            .. Encoded.UInt32(0x01020304),
            .. Encoded.UInt64(0x05060708090A0B0C),
            .. Encoded.UInt32(0x0D0E0F10),
            0x11,
            .. Encoded.UInt32(0x12131415),
        ];
        byte[] answer = [.. Encoded.UInt32(PrDropInventoryItem.RegistryId)];

        Assert.Equal(expected, Encoded.Bytes(drop.Write));
        Assert.Equal(drop, PqDropInventoryItem.TryRead(expected).Packet);
        Assert.Equal(answer, Encoded.Bytes(new PrDropInventoryItem().Write));
        Assert.Equal(new PrDropInventoryItem(), PrDropInventoryItem.TryRead(answer).Packet);
    }

    [Fact]
    public void AUseIsTheSlotTheItemWhatItIsItsInventoryThenTheText()
    {
        var use = new PqUseInventoryItem(0x01, 0x0203040506070809, 0x0A0B0C0D, 0x0E0F1011, "Rồng");
        byte[] expected =
        [
            .. Encoded.UInt32(PqUseInventoryItem.RegistryId),
            0x01,
            .. Encoded.UInt64(0x0203040506070809),
            .. Encoded.UInt32(0x0A0B0C0D),
            .. Encoded.UInt32(0x0E0F1011),
            .. Encoded.Utf16("Rồng"),
        ];

        Assert.Equal(expected, Encoded.Bytes(use.Write));
        Assert.Equal(use, PqUseInventoryItem.TryRead(expected).Packet);
    }

    [Fact]
    public void AUseIsAnsweredWithTheSlotWhatWasUsedTheResultThenTheText()
    {
        var answer = new PrUseInventoryItem(0x01, 0x02030405, UseItemResult.NameTaken, "Rồng");
        byte[] expected = [.. Encoded.UInt32(PrUseInventoryItem.RegistryId), 0x01, .. Encoded.UInt32(0x02030405), 0x02, .. Encoded.Utf16("Rồng")];

        Assert.Equal(expected, Encoded.Bytes(answer.Write));
        Assert.Equal(answer, PrUseInventoryItem.TryRead(expected).Packet);
    }

    [Fact]
    public void TheUseResultsAreTheClientsNumbers()
    {
        Assert.Equal(0, (byte)UseItemResult.Used);
        Assert.Equal(1, (byte)UseItemResult.Failed);
        Assert.Equal(2, (byte)UseItemResult.NameTaken);
        Assert.Equal(3, (byte)UseItemResult.SoulPointsFull);
    }

    [Fact]
    public void ABodyCutShortOrWithBytesLeftOverIsRefused()
    {
        // A body that ends in a counted list or text is short of what its count promises.
        (byte[] Body, Func<byte[], PacketError> Read, PacketError CutShort)[] packets =
        [
            (Encoded.Bytes(new PcUpdateInventory(0x01, Bag).Write), body => PcUpdateInventory.TryRead(body).Error, PacketError.CountOutOfRange),
            (Encoded.Bytes(new PqUpdateExpiredInventory(0x01, 0x02030405).Write), body => PqUpdateExpiredInventory.TryRead(body).Error, PacketError.Truncated),
            (Encoded.Bytes(new PcExpiredItem(0x01, [new ExpiredItem(0x02030405, GameDateTime.Never)]).Write), body => PcExpiredItem.TryRead(body).Error, PacketError.CountOutOfRange),
            (Encoded.Bytes(new PqMoveInventoryItem(1, 2, 3, 4, 5, 6, 7, 8).Write), body => PqMoveInventoryItem.TryRead(body).Error, PacketError.Truncated),
            (Encoded.Bytes(new PrMoveInventoryItem(1, 2).Write), body => PrMoveInventoryItem.TryRead(body).Error, PacketError.Truncated),
            (Encoded.Bytes(new PqDropInventoryItem(1, 2, 3, 4, 5).Write), body => PqDropInventoryItem.TryRead(body).Error, PacketError.Truncated),
            (Encoded.Bytes(new PrDropInventoryItem().Write), body => PrDropInventoryItem.TryRead(body).Error, PacketError.Truncated),
            (Encoded.Bytes(new PqUseInventoryItem(1, 2, 3, 4, "Rồng").Write), body => PqUseInventoryItem.TryRead(body).Error, PacketError.CountOutOfRange),
            (Encoded.Bytes(new PrUseInventoryItem(1, 2, UseItemResult.Used, "Rồng").Write), body => PrUseInventoryItem.TryRead(body).Error, PacketError.CountOutOfRange),
        ];

        foreach (var (body, read, cutShort) in packets)
        {
            Assert.Equal(cutShort, read(body[..^1]));
            Assert.Equal(PacketError.TrailingBytes, read([.. body, 0x00]));
        }
    }

    // An update of the bag whose hat carries the option list written in optionList.
    private static byte[] UpdateBytes(byte[] optionList) =>
    [
        .. Encoded.UInt32(PcUpdateInventory.RegistryId), 0x01,
        .. Encoded.UInt32(Inventory.RegistryId), .. Encoded.UInt32(0x41424344), 0x45, 0x46,
        .. Encoded.UInt32(2), .. HatBytes()[..^1], 0x01, .. optionList, .. PotionBytes(),
    ];

    private static byte[] BagBytes() =>
    [
        .. Encoded.UInt32(Inventory.RegistryId), .. Encoded.UInt32(0x41424344), 0x45, 0x46,
        .. Encoded.UInt32(2), .. HatBytes(), .. PotionBytes(),
    ];

    private static byte[] HatBytes() =>
    [
        .. Encoded.UInt64(0x0102030405060708), 0x09, .. Encoded.UInt32(0x0A0B0C0D), .. Encoded.UInt16(0x0E0F), 0x10,
        .. Encoded.UInt32(0x1112_1314), .. Encoded.UInt16(0x1516), .. Encoded.UInt16(0x1718), .. Encoded.UInt16(0x191A), 0x00,
    ];

    private static byte[] PotionBytes() =>
    [
        .. Encoded.UInt64(0x2122232425262728), 0x29, .. Encoded.UInt32(0x2A2B2C2D), .. Encoded.UInt16(0x2E2F), 0x30,
        .. Encoded.UInt32(uint.MaxValue), .. Encoded.UInt16(0x3132), .. Encoded.UInt16(0x3334), .. Encoded.UInt16(0x3536), 0x00,
    ];
}
