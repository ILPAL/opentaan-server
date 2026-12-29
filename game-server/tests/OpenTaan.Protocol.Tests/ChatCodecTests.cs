using OpenTaan.Protocol;
using OpenTaan.Protocol.Chat;

namespace OpenTaan.Tests.Protocol;

public sealed class ChatCodecTests
{
    private static readonly byte[] Whisper =
    [
        0x5A, 0x03, 0x16, 0x10, // PcChatMsg
        0xA7, 0x02, 0x2E, 0x0A, // ChatMsg
        4,
        0x40, 0x30, 0x20, 0x10, // character id
        0x80, 0x70, 0x60, 0x50, // guild id
        1, 0, 0, 0, 0x2F, 0, // reserved
        3, 0, 0, 0, 0x00, 0xAC, 0x3D, 0xD8, 0x00, 0xDE, // message
        1, 0, 0, 0, 0x41, 0, // sender name
        1, 0, 0, 0, 0x42, 0, // target name
    ];

    [Fact]
    public void ChatCarriesATaggedMessageAndCountsUtf16CodeUnits()
    {
        var expected = new PcChatMsg(new ChatMsg(ChatType.WhisperTo, 0x10203040, 0x50607080, "/", "가😀", "A", "B"));

        Assert.Equal(Whisper, Encoded.Bytes(expected.Write));
        Assert.Equal(expected, PcChatMsg.TryRead(Whisper).Packet);
    }

    [Theory]
    [InlineData(1, ChatType.Lobby)]
    [InlineData(2, ChatType.Room)]
    [InlineData(5, ChatType.WhisperFrom)]
    [InlineData(6, ChatType.Guild)]
    [InlineData(255, (ChatType)255)]
    public void ChatKeepsTheWireType(byte wireType, ChatType expected)
    {
        byte[] packet = [.. Whisper];
        packet[8] = wireType;

        var decoded = PcChatMsg.TryRead(packet);

        Assert.True(decoded.Succeeded);
        Assert.Equal(expected, decoded.Packet.Message.Type);
        Assert.Equal(packet, Encoded.Bytes(decoded.Packet.Write));
    }

    [Fact]
    public void ChatRejectsWrongIdsTruncationInvalidUtf16AndTrailingBytes()
    {
        byte[] wrongOuterId = [0, 0, 0, 0, .. Whisper[4..]];
        byte[] wrongInnerId = [.. Whisper[..4], 0, 0, 0, 0, .. Whisper[8..]];
        byte[] hugeLength = [.. Whisper[..17], 0xFF, 0xFF, 0xFF, 0xFF, .. Whisper[21..]];
        byte[] invalidText = [.. Whisper[..21], 0, 0xD8, .. Whisper[23..]];

        Assert.Equal(PacketError.WrongRegistryId, PcChatMsg.TryRead(wrongOuterId).Error);
        Assert.Equal(PacketError.WrongRegistryId, PcChatMsg.TryRead(wrongInnerId).Error);
        Assert.Equal(PacketError.Truncated, PcChatMsg.TryRead(Whisper.AsSpan(0, 4)).Error);
        Assert.Equal(PacketError.CountOutOfRange, PcChatMsg.TryRead(hugeLength).Error);
        Assert.Equal(PacketError.InvalidText, PcChatMsg.TryRead(invalidText).Error);
        Assert.Equal(PacketError.TrailingBytes, PcChatMsg.TryRead([.. Whisper, 0]).Error);
    }

    [Fact]
    public void ChatErrorCarriesASingleCodeByte()
    {
        byte[] body = [0x3D, 0x04, 0x0F, 0x18, 3];
        var packet = new PcChatError(ChatError.NoSuchUser);

        Assert.Equal(body, Encoded.Bytes(packet.Write));
        Assert.Equal(packet, PcChatError.TryRead(body).Packet);
        Assert.Equal(PacketError.Truncated, PcChatError.TryRead(body.AsSpan(0, 4)).Error);
        Assert.Equal(PacketError.TrailingBytes, PcChatError.TryRead([.. body, 0]).Error);
    }
}
