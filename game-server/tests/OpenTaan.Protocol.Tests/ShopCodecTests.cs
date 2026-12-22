using OpenTaan.Protocol;
using OpenTaan.Protocol.Mail;
using OpenTaan.Protocol.Shop;

namespace OpenTaan.Tests.Protocol;

/// <summary>
/// Buying a row of the shop and giving a cart away. Every value here is invented, each
/// field's bytes unlike its neighbours', and every expected body is written out by hand
/// from the client's layout.
/// </summary>
public sealed class ShopCodecTests
{
    // A row given: its id, then its three fields and three variants.
    private const int GiftItemSize = sizeof(uint) + (3 * sizeof(uint)) + (3 * sizeof(ushort));

    private static readonly GiftItem Hat = new(0x01020304, 0x05060708, 0x090A0B0C, 0x0D0E, 0x0F10, 0x1112);

    private static readonly GiftItem Potion = new(0x21222324, 0x25262728, 0x292A2B2C, 0x2D2E, 0x2F30, 0x3132);

    [Fact]
    public void ABuyIsTheSlotTheCharacterTheWearFlagTheRowAndPriceThenEachItemsTarget()
    {
        var buy = new PqShopBuyItem(
            0x01,
            0x02030405,
            WearsAfterBuying: true,
            0x06070809,
            0x0A0B0C0D,
            new ShopBuyTarget(0x11121314, 0x15, 0x16171819, 0x1A1B, 0x1C1D, 0x1E1F),
            new ShopBuyTarget(0x21222324, ShopBuyTarget.NoPart, 0x26272829, 0x2A2B, 0x2C2D, 0x2E2F));
        byte[] expected =
        [
            .. Encoded.UInt32(PqShopBuyItem.RegistryId),
            0x01,
            .. Encoded.UInt32(0x02030405),
            0x01,
            .. Encoded.UInt32(0x06070809),
            .. Encoded.UInt32(0x0A0B0C0D),
            .. Encoded.UInt32(0x11121314), 0x15, .. Encoded.UInt32(0x16171819), .. Encoded.UInt16(0x1A1B), .. Encoded.UInt16(0x1C1D), .. Encoded.UInt16(0x1E1F),
            .. Encoded.UInt32(0x21222324), 0xFF, .. Encoded.UInt32(0x26272829), .. Encoded.UInt16(0x2A2B), .. Encoded.UInt16(0x2C2D), .. Encoded.UInt16(0x2E2F),
        ];

        Assert.Equal(expected, Encoded.Bytes(buy.Write));
        Assert.Equal(buy, PqShopBuyItem.TryRead(expected).Packet);
    }

    [Fact]
    public void AWearFlagOtherThanZeroOrOneIsRefused()
    {
        var body = Encoded.Bytes(new PqShopBuyItem(0, 0, false, 0, 0, default, default).Write);
        body[sizeof(uint) + sizeof(byte) + sizeof(uint)] = 0x02;

        Assert.Equal(PacketError.UnexpectedValue, PqShopBuyItem.TryRead(body).Error);
    }

    [Fact]
    public void ABuyIsAnsweredWithTheStatusTheWearFlagThenTheRow()
    {
        var answer = new PrShopBuyItem(BuyStatus.NotEnoughCash, WearsAfterBuying: true, 0x01020304);
        byte[] expected = [.. Encoded.UInt32(PrShopBuyItem.RegistryId), .. Encoded.UInt32(156), 0x01, .. Encoded.UInt32(0x01020304)];

        Assert.Equal(expected, Encoded.Bytes(answer.Write));
        Assert.Equal(answer, PrShopBuyItem.TryRead(expected).Packet);
    }

    [Fact]
    public void TheBuyStatusesAreTheClientsNumbers()
    {
        uint[] expected = [0, 1, 150, 151, 152, 153, 154, 155, 156, 157, 158, 159];

        Assert.Equal(expected, Enum.GetValues<BuyStatus>().Select(status => (uint)status));
    }

    [Fact]
    public void AGiftIsTheSlotTheSenderTheRecipientTheTotalsTheMessageThenEachRowAsAnObject()
    {
        var gift = new PcShopGiftItem(0x01, 0x02030405, "Kimi", 0x06070809, "Rồng", 0x0A0B0C0D, 0x0E0F1011, "Chúc mừng", [Hat, Potion]);
        byte[] expected =
        [
            .. Encoded.UInt32(PcShopGiftItem.RegistryId),
            0x01,
            .. Encoded.UInt32(0x02030405), .. Encoded.Utf16("Kimi"),
            .. Encoded.UInt32(0x06070809), .. Encoded.Utf16("Rồng"),
            .. Encoded.UInt32(0x0A0B0C0D),
            .. Encoded.UInt32(0x0E0F1011),
            .. Encoded.Utf16("Chúc mừng"),
            .. Encoded.UInt32(2), .. HatBytes(), .. PotionBytes(),
        ];

        Assert.Equal(expected, Encoded.Bytes(gift.Write));
        Assert.Equal(gift, PcShopGiftItem.TryRead(expected).Packet);
    }

    [Fact]
    public void GiftsAreEqualOnlyForTheSameFieldsAndTheSameRowsInTheSameOrder()
    {
        PcShopGiftItem Gift(params GiftItem[] items) => new(0x01, 0x02030405, "Kimi", 0x06070809, "Rồng", 0x0A0B0C0D, 0x0E0F1011, "Chúc mừng", items);
        var gift = Gift(Hat, Potion);

        Assert.Equal(gift, Gift(Hat, Potion));
        Assert.Equal(gift.GetHashCode(), Gift(Hat, Potion).GetHashCode());
        Assert.NotEqual(gift, Gift(Potion, Hat));
        Assert.NotEqual(gift, Gift(Hat));
        Assert.NotEqual(gift, gift with { RecipientName = "Kim" });
        Assert.NotEqual(gift, gift with { Message = string.Empty });
        Assert.NotEqual(gift, gift with { CashTotal = 0 });
    }

    [Fact]
    public void AGiftRowOfAnotherClassIsRefused()
    {
        byte[] body =
        [
            .. Encoded.UInt32(PcShopGiftItem.RegistryId), 0x01,
            .. Encoded.UInt32(0), .. Encoded.Utf16(string.Empty),
            .. Encoded.UInt32(0), .. Encoded.Utf16(string.Empty),
            .. Encoded.UInt32(0), .. Encoded.UInt32(0), .. Encoded.Utf16(string.Empty),
            .. Encoded.UInt32(1), .. Encoded.UInt32(MailAttachGold.RegistryId), .. new byte[GiftItemSize - sizeof(uint)],
        ];

        Assert.Equal(PacketError.WrongRegistryId, PcShopGiftItem.TryRead(body).Error);
    }

    [Fact]
    public void AGiftIsAnsweredWithOneByte()
    {
        var answer = new PrShopGiftItem(GiftResult.LeagueItem);
        byte[] expected = [.. Encoded.UInt32(PrShopGiftItem.RegistryId), 11];

        Assert.Equal(expected, Encoded.Bytes(answer.Write));
        Assert.Equal(answer, PrShopGiftItem.TryRead(expected).Packet);
    }

    [Fact]
    public void TheGiftResultsAreTheClientsNumbersAndNeverTheOneThatLeavesItWaiting()
    {
        byte[] expected = [0, 1, 2, 3, 5, 6, 7, 8, 9, 10, 11, 12, 13];

        Assert.Equal(expected, Enum.GetValues<GiftResult>().Select(result => (byte)result));
    }

    [Fact]
    public void ABodyCutShortOrWithBytesLeftOverIsRefused()
    {
        // A body that ends in a counted list is short of what its count promises.
        (byte[] Body, Func<byte[], PacketError> Read, PacketError CutShort)[] packets =
        [
            (Encoded.Bytes(new PqShopBuyItem(1, 2, true, 3, 4, default, default).Write), body => PqShopBuyItem.TryRead(body).Error, PacketError.Truncated),
            (Encoded.Bytes(new PrShopBuyItem(BuyStatus.Bought, false, 1).Write), body => PrShopBuyItem.TryRead(body).Error, PacketError.Truncated),
            (Encoded.Bytes(new PcShopGiftItem(1, 2, "Kimi", 3, "Rồng", 4, 5, "Chúc mừng", [Hat]).Write), body => PcShopGiftItem.TryRead(body).Error, PacketError.CountOutOfRange),
            (Encoded.Bytes(new PrShopGiftItem(GiftResult.Sent).Write), body => PrShopGiftItem.TryRead(body).Error, PacketError.Truncated),
        ];

        foreach (var (body, read, cutShort) in packets)
        {
            Assert.Equal(cutShort, read(body[..^1]));
            Assert.Equal(PacketError.TrailingBytes, read([.. body, 0x00]));
        }
    }

    private static byte[] HatBytes() =>
    [
        .. Encoded.UInt32(GiftItem.RegistryId), .. Encoded.UInt32(0x01020304), .. Encoded.UInt32(0x05060708), .. Encoded.UInt32(0x090A0B0C),
        .. Encoded.UInt16(0x0D0E), .. Encoded.UInt16(0x0F10), .. Encoded.UInt16(0x1112),
    ];

    private static byte[] PotionBytes() =>
    [
        .. Encoded.UInt32(GiftItem.RegistryId), .. Encoded.UInt32(0x21222324), .. Encoded.UInt32(0x25262728), .. Encoded.UInt32(0x292A2B2C),
        .. Encoded.UInt16(0x2D2E), .. Encoded.UInt16(0x2F30), .. Encoded.UInt16(0x3132),
    ];
}
