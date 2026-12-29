using System.Buffers;

namespace OpenTaan.Protocol.Friends;

/// <summary>Reports the outcome of a block or unblock request. Status zero means success.</summary>
[WireClass("PrBlockFriend")]
public sealed record PrBlockFriend(byte StatusCode, uint CharacterId, bool Block) : IPacket
{
    public static uint RegistryId => WireIdentity<PrBlockFriend>.RegistryId;

    public static PacketReadResult<PrBlockFriend> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var statusCode = reader.ReadByte();
        var characterId = reader.ReadUInt32();
        var block = reader.ReadBoolean();
        return reader.Finish(new PrBlockFriend(statusCode, characterId, block));
    }

    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(StatusCode);
        writer.WriteUInt32(CharacterId);
        writer.WriteBoolean(Block);
    }
}
