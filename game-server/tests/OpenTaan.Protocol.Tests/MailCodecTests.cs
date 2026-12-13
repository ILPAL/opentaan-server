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
}
