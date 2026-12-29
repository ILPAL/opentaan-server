using System.Buffers;

namespace OpenTaan.Protocol.Guilds;

/// <summary>Asks to move a member of the player's guild one grade up or down.</summary>
/// <param name="CharacterId">The member.</param>
/// <param name="Promote">Up when true, down when false.</param>
[WireClass("PqGuildMemberGrade")]
public sealed record PqGuildMemberGrade(uint CharacterId, bool Promote) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PqGuildMemberGrade>.RegistryId;

    /// <summary>Reads a body the client sent.</summary>
    public static PacketReadResult<PqGuildMemberGrade> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var characterId = reader.ReadUInt32();
        var promote = reader.ReadBoolean();
        return reader.Finish(new PqGuildMemberGrade(characterId, promote));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32(CharacterId);
        writer.WriteBoolean(Promote);
    }
}
