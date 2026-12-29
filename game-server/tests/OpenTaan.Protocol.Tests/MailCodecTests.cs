using OpenTaan.Protocol;
using OpenTaan.Protocol.Mail;

namespace OpenTaan.Tests.Protocol;

public sealed class MailCodecTests
{
    [Fact]
    public void EmptyAndPopulatedMailboxesCarryAnSEnvelope()
    {
        var empty = Convert.FromHexString("9904501D0000000000000000000A00000053000000000000000000");
        var populated = Convert.FromHexString(
            "9904501D0101000000010000005D00000053002C0B16EE010000000F034A0D0500000000F1536506000000" +
            "530079007300740065006D000A0400000047006F006C0064000600000052006500770061007200640001000000" +
            "03010000005E059727030000006700000000FA000000");
        var letter = new MailInfo(5, 1_700_000_000, "System", MailKind.System, "Gold", "Reward", 1, MailState.Unread,
            [new MailAttachGold(3, 0, 250)]);

        Assert.Equal(empty, Encoded.Bytes(new PcUpdateMail(0, 0, 0, []).Write));
        Assert.Equal(populated, Encoded.Bytes(new PcUpdateMail(1, 1, 1, [letter]).Write));
        Assert.Equal(PcUpdateMail.EmptyBodySize + letter.WireSize, populated.Length);
        var read = PcUpdateMail.TryRead(populated).Packet!;
        Assert.Equal("Reward", Assert.Single(read.Letters).Body);
        Assert.Equal(letter.Attachments, Assert.Single(read.Letters).Attachments);
    }

    [Fact]
    public void AClaimEchoesTheWholeTaggedGoldObject()
    {
        var bytes = Convert.FromHexString("9404F41C0105000000010000005E059727030000006700000000FA000000");
        var packet = new PqAcceptMail(1, 5, [new MailAttachGold(3, 0, 250)]);
        var read = PqAcceptMail.TryRead(bytes).Packet!;

        Assert.Equal(bytes, Encoded.Bytes(packet.Write));
        Assert.Equal(packet.Attachments, read.Attachments);
        Assert.Null(PqAcceptMail.TryRead(bytes[..^1]).Packet);
    }

    [Fact]
    public void AnItemAttachmentIsTheSameHeadWithTypeOneHundredAndTwoThenTheItem()
    {
        var item = new MailAttachItem(0x01020304, 0x05060708, 0x090A0B0C, 0x0D0E, 0x0F10, 0x1112, 0x1314, 0x1516);
        var claim = new PqAcceptMail(1, 5, [item]);
        byte[] expected = [.. Encoded.UInt32(PqAcceptMail.RegistryId), 0x01, .. Encoded.UInt32(5), .. Encoded.UInt32(1), .. ItemBytes()];

        Assert.Equal(expected, Encoded.Bytes(claim.Write));
        Assert.Equal(item, Assert.Single(PqAcceptMail.TryRead(expected).Packet!.Attachments));
    }

    [Fact]
    public void ALetterAndItsClaimMayCarryGoldAndItemsInAnyOrderEachReadByItsOwnClass()
    {
        var gold = new MailAttachGold(0x21222324, 0, 0x25262728);
        var item = new MailAttachItem(0x01020304, 0x05060708, 0x090A0B0C, 0x0D0E, 0x0F10, 0x1112, 0x1314, 0x1516);
        MailAttachment[] attachments = [item, gold, item with { AttachmentId = 0x31323334 }];
        var letter = new MailInfo(5, 1_700_000_000, "Kimi", MailKind.Normal, "Quà", "Chúc mừng", 1, MailState.Unread, attachments);
        var mailbox = new PcUpdateMail(0, 1, 1, [letter]);
        var claim = new PqAcceptMail(0, 5, attachments);

        var body = Encoded.Bytes(mailbox.Write);
        Assert.Equal(attachments, Assert.Single(PcUpdateMail.TryRead(body).Packet!.Letters).Attachments);
        Assert.Equal(PcUpdateMail.EmptyBodySize + letter.WireSize, body.Length);
        Assert.Equal(attachments, PqAcceptMail.TryRead(Encoded.Bytes(claim.Write)).Packet!.Attachments);
    }

    [Fact]
    public void AnAttachmentWhoseTypeByteIsNotItsClassesIsRefused()
    {
        var item = ItemBytes();
        item[sizeof(uint) + sizeof(uint)] = 103;
        var gold = Convert.FromHexString("5E059727030000006600000000FA000000");

        Assert.Equal(PacketError.UnexpectedValue, PqAcceptMail.TryRead([.. Encoded.UInt32(PqAcceptMail.RegistryId), 0x01, .. Encoded.UInt32(5), .. Encoded.UInt32(1), .. item]).Error);
        Assert.Equal(PacketError.UnexpectedValue, PqAcceptMail.TryRead([.. Encoded.UInt32(PqAcceptMail.RegistryId), 0x01, .. Encoded.UInt32(5), .. Encoded.UInt32(1), .. gold]).Error);
    }

    [Fact]
    public void AnAttachmentOfAnyOtherClassIsRefused()
    {
        byte[] body = [.. Encoded.UInt32(PqAcceptMail.RegistryId), 0x01, .. Encoded.UInt32(5), .. Encoded.UInt32(1), .. Encoded.UInt32(MailInfo.RegistryId), .. new byte[13]];

        Assert.Equal(PacketError.WrongRegistryId, PqAcceptMail.TryRead(body).Error);
    }

    private static byte[] ItemBytes() =>
    [
        .. Encoded.UInt32(MailAttachItem.RegistryId), .. Encoded.UInt32(0x01020304), 102, .. Encoded.UInt32(0x05060708),
        .. Encoded.UInt32(0x090A0B0C), .. Encoded.UInt16(0x0D0E), .. Encoded.UInt16(0x0F10),
        .. Encoded.UInt16(0x1112), .. Encoded.UInt16(0x1314), .. Encoded.UInt16(0x1516),
    ];
}
