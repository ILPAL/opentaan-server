using System.Buffers;

namespace OpenTaan.Protocol.Guilds;

/// <summary>Asks to hand the player's guild over to another member.</summary>
/// <param name="CharacterId">The member who is to be master.</param>
[WireClass("PqSetGuildMaster")]
public sealed record PqSetGuildMaster(uint CharacterId) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PqSetGuildMaster>.RegistryId;

    /// <summary>Reads a body the client sent.</summary>
    public static PacketReadResult<PqSetGuildMaster> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var characterId = reader.ReadUInt32();
        return reader.Finish(new PqSetGuildMaster(characterId));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32(CharacterId);
    }
}
