using System.Buffers;

namespace OpenTaan.Protocol.Chat;

/// <summary>A client-localized error for a chat request.</summary>
[WireClass("PcChatError")]
public sealed record PcChatError(ChatError Error) : IPacket
{
    public static uint RegistryId => WireIdentity<PcChatError>.RegistryId;

    public static PacketReadResult<PcChatError> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var error = (ChatError)reader.ReadByte();
        return reader.Finish(new PcChatError(error));
    }

    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte((byte)Error);
    }
}
