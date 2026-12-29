using System.Buffers;

namespace OpenTaan.Protocol.Friends;

/// <summary>Tells a player that a friend, or a member of its guild, reached a level.</summary>
/// <remarks>
/// The client looks a guild's member up without checking that it has a guild, and one with
/// none fails. So name <see cref="LevelUpdateList.Guild"/> only to a client that was sent its
/// guild and has not left it since.
/// </remarks>
/// <param name="CharacterId">The friend or member.</param>
/// <param name="Level">Its level now.</param>
/// <param name="List">Which list it is in.</param>
[WireClass("PcFriendLevelUpdate")]
public sealed record PcFriendLevelUpdate(uint CharacterId, uint Level, LevelUpdateList List) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PcFriendLevelUpdate>.RegistryId;

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    public static PacketReadResult<PcFriendLevelUpdate> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var characterId = reader.ReadUInt32();
        var level = reader.ReadUInt32();
        var list = (LevelUpdateList)reader.ReadByte();
        return reader.Finish(new PcFriendLevelUpdate(characterId, level, list));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32(CharacterId);
        writer.WriteUInt32(Level);
        writer.WriteByte((byte)List);
    }
}
