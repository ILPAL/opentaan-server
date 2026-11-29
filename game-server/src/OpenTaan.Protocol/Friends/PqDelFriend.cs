using System.Buffers;

namespace OpenTaan.Protocol.Friends;

/// <summary>Asks to delete the friend identified by the character and list entry.</summary>
[WireClass("PqDelFriend")]
public sealed record PqDelFriend(uint CharacterId, uint FriendRecordId) : IPacket
{
    public static uint RegistryId => WireIdentity<PqDelFriend>.RegistryId;

    public static PacketReadResult<PqDelFriend> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var characterId = reader.ReadUInt32();
        var friendRecordId = reader.ReadUInt32();
        return reader.Finish(new PqDelFriend(characterId, friendRecordId));
    }

    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32(CharacterId);
        writer.WriteUInt32(FriendRecordId);
    }
}
