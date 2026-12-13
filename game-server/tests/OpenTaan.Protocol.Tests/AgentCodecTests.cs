using OpenTaan.Protocol;
using OpenTaan.Protocol.Accounts;
using OpenTaan.Protocol.Agents;

namespace OpenTaan.Tests.Protocol;

public sealed class AgentCodecTests
{
    [Fact]
    public void AgentListCarriesCountedNamesKeysAndAddressesInline()
    {
        GameAgentEntry[] entries =
        [
            new("messenger", 0x11223344, new ConnectionAddress(0x010200C0, 2180)),
            new("Phụ", 0x55667788, new ConnectionAddress(0x026433C6, 4321)),
        ];
        byte[] body =
        [
            .. Encoded.UInt32(0x2BC305B8), .. Encoded.UInt32(2),
            .. Encoded.Utf16("messenger"), .. Encoded.UInt32(0x11223344), 192, 0, 2, 1, .. Encoded.UInt16(2180),
            .. Encoded.Utf16("Phụ"), .. Encoded.UInt32(0x55667788), 198, 51, 100, 2, .. Encoded.UInt16(4321),
        ];

        Assert.Equal(body, Encoded.Bytes(new PcGameAgentList(entries).Write));
        Assert.Equal(entries, PcGameAgentList.TryRead(body).Packet!.Entries);
        Assert.Equal(PacketError.CountOutOfRange, PcGameAgentList.TryRead(body[..8]).Error);
    }

    [Fact]
    public void AgentLoginCarriesTheAccountCharacterAndPlayerIdsInOrder()
    {
        var request = new PqLoginAgent(0x01020304, 0x11121314, 0x21222324, new ConnectionAddress(0x016433C6, 0));
        byte[] body =
        [
            .. Encoded.UInt32(0x1D8504A9), .. Encoded.UInt32(0x01020304), .. Encoded.UInt32(0x11121314),
            .. Encoded.UInt32(0x21222324), 198, 51, 100, 1, 0, 0,
        ];

        Assert.Equal(PqLoginAgent.BodySize, body.Length);
        Assert.Equal(body, Encoded.Bytes(request.Write));
        Assert.Equal(request, PqLoginAgent.TryRead(body).Packet);
        Assert.Equal(PacketError.Truncated, PqLoginAgent.TryRead(body[..^1]).Error);
        Assert.Equal(PacketError.TrailingBytes, PqLoginAgent.TryRead([.. body, 0]).Error);
    }

    [Fact]
    public void AgentLoginReplyCarriesAByteAndA32BitValue()
    {
        var reply = new PrLoginAgent(1, 0x11223344);
        byte[] body = [.. Encoded.UInt32(0x1D9004AA), 1, .. Encoded.UInt32(0x11223344)];

        Assert.Equal(body, Encoded.Bytes(reply.Write));
        Assert.Equal(reply, PrLoginAgent.TryRead(body).Packet);
    }

    [Fact]
    public void UserInfoRequestCarriesTheCharacterId()
    {
        var request = new PqUserInfo(0x11121314);
        byte[] body = [.. Encoded.UInt32(0x152703EC), .. Encoded.UInt32(0x11121314)];

        Assert.Equal(body, Encoded.Bytes(request.Write));
        Assert.Equal(request, PqUserInfo.TryRead(body).Packet);
        Assert.Equal(PacketError.Truncated, PqUserInfo.TryRead(body[..^1]).Error);
        Assert.Equal(PacketError.TrailingBytes, PqUserInfo.TryRead([.. body, 0]).Error);
    }

    [Fact]
    public void UserInfoReplyCarriesEachObjectBehindAFlagThenTheGuild()
    {
        var reply = new PrUserInfo(CharacterSamples.Character, CharacterSamples.Appearance, "Rồng", 0x21222324);
        byte[] body =
        [
            .. Encoded.UInt32(0x153003ED), 1, .. CharacterSamples.CharacterBytes, 1, .. CharacterSamples.AppearanceBytes,
            .. Encoded.Utf16("Rồng"), .. Encoded.UInt32(0x21222324),
        ];

        Assert.Equal(body, Encoded.Bytes(reply.Write));
        Assert.Equal(reply, PrUserInfo.TryRead(body).Packet);
        Assert.Equal(PacketError.Truncated, PrUserInfo.TryRead(body[..^1]).Error);
        Assert.Equal(PacketError.TrailingBytes, PrUserInfo.TryRead([.. body, 0]).Error);
    }

    [Fact]
    public void UserInfoReplyForNoCharacterClearsBothFlags()
    {
        byte[] body = [.. Encoded.UInt32(0x153003ED), 0, 0, .. Encoded.Utf16(string.Empty), .. Encoded.UInt32(0)];

        Assert.Equal(body, Encoded.Bytes(PrUserInfo.NotFound.Write));
        Assert.Equal(PrUserInfo.NotFound, PrUserInfo.TryRead(body).Packet);
    }

    [Fact]
    public void UserInfoReplyRefusesAnotherClassOrFlagValueWhereAnObjectBelongs()
    {
        byte[] appearanceFirst =
        [
            .. Encoded.UInt32(0x153003ED), 1, .. CharacterSamples.AppearanceBytes, 0,
            .. Encoded.Utf16(string.Empty), .. Encoded.UInt32(0),
        ];
        byte[] badFlag = [.. Encoded.UInt32(0x153003ED), 2, 0, .. Encoded.Utf16(string.Empty), .. Encoded.UInt32(0)];

        Assert.Equal(PacketError.WrongRegistryId, PrUserInfo.TryRead(appearanceFirst).Error);
        Assert.Equal(PacketError.UnexpectedValue, PrUserInfo.TryRead(badFlag).Error);
    }
}
