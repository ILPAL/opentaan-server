using System.Buffers;

namespace OpenTaan.Protocol.Friends;

/// <summary>Reports whether a friend entry was deleted. Status zero means success.</summary>
[WireClass("PrDelFriend")]
public sealed record PrDelFriend(byte StatusCode, uint CharacterId, uint FriendRecordId) : IPacket
{
    public static uint RegistryId => WireIdentity<PrDelFriend>.RegistryId;

    public static PacketReadResult<PrDelFriend> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var statusCode = reader.ReadByte();
        var characterId = reader.ReadUInt32();
        var friendRecordId = reader.ReadUInt32();
        return reader.Finish(new PrDelFriend(statusCode, characterId, friendRecordId));
    }

    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(StatusCode);
        writer.WriteUInt32(CharacterId);
        writer.WriteUInt32(FriendRecordId);
    }
}
