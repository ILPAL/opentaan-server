using System.Buffers;

namespace OpenTaan.Protocol.Guilds;

/// <summary>Asks to take a character out of the player's guild: its own, to leave, or another member's, to expel it.</summary>
/// <param name="GroupId">The <see cref="GuildGroup"/> the client has the character in.</param>
/// <param name="CharacterId">The character that is to go.</param>
[WireClass("PqQuitGuild")]
public sealed record PqQuitGuild(uint GroupId, uint CharacterId) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PqQuitGuild>.RegistryId;

    /// <summary>Reads a body the client sent.</summary>
    public static PacketReadResult<PqQuitGuild> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var groupId = reader.ReadUInt32();
        var characterId = reader.ReadUInt32();
        return reader.Finish(new PqQuitGuild(groupId, characterId));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32(GroupId);
        writer.WriteUInt32(CharacterId);
    }
}
