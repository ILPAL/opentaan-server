using System.Buffers;

namespace OpenTaan.Protocol.Friends;

/// <summary>Updates a friend's displayed online status and location. A zero flag on the wire means online.</summary>
[WireClass("PcFriendState")]
public sealed record PcFriendState(uint CharacterId, bool IsOnline, string Location) : IPacket
{
    public static uint RegistryId => WireIdentity<PcFriendState>.RegistryId;

    public static PacketReadResult<PcFriendState> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var characterId = reader.ReadUInt32();
        var isOnline = !reader.ReadBoolean();
        var location = reader.ReadUtf16String();
        return reader.Finish(new PcFriendState(characterId, isOnline, location));
    }

    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32(CharacterId);
        writer.WriteBoolean(!IsOnline);
        writer.WriteUtf16String(Location);
    }
}
