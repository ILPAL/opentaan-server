using System.Buffers;

namespace OpenTaan.Protocol.Chat;

/// <summary>A chat line sent by the client or delivered by the server.</summary>
[WireClass("PcChatMsg")]
public sealed record PcChatMsg(ChatMsg Message) : IPacket
{
    public static uint RegistryId => WireIdentity<PcChatMsg>.RegistryId;

    public ChatMsg Message { get; } = Message ?? throw new ArgumentNullException(nameof(Message));

    public static PacketReadResult<PcChatMsg> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var message = ChatMsg.ReadFrom(ref reader);
        return reader.Finish(new PcChatMsg(message));
    }

    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        Message.WriteTo(writer);
    }
}
