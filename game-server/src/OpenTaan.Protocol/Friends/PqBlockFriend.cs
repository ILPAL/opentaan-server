using System.Buffers;

namespace OpenTaan.Protocol.Friends;

/// <summary>Asks to block or unblock the friend identified by the character and list entry.</summary>
[WireClass("PqBlockFriend")]
public sealed record PqBlockFriend(uint CharacterId, uint FriendRecordId, bool Block) : IPacket
{
    public static uint RegistryId => WireIdentity<PqBlockFriend>.RegistryId;

    public static PacketReadResult<PqBlockFriend> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var characterId = reader.ReadUInt32();
        var friendRecordId = reader.ReadUInt32();
        var block = reader.ReadBoolean();
        return reader.Finish(new PqBlockFriend(characterId, friendRecordId, block));
    }

    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32(CharacterId);
        writer.WriteUInt32(FriendRecordId);
        writer.WriteBoolean(Block);
    }
}
