using System.Buffers;

namespace OpenTaan.Protocol.Rankings;

/// <summary>Asks for the place of the player's own character, as the ranking of characters opens.</summary>
/// <param name="CharacterId">The player's first character, as the client has it.</param>
[WireClass("PqGetUserRank")]
public sealed record PqGetUserRank(uint CharacterId) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PqGetUserRank>.RegistryId;

    /// <summary>Reads a body the client sent.</summary>
    public static PacketReadResult<PqGetUserRank> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var characterId = reader.ReadUInt32();
        return reader.Finish(new PqGetUserRank(characterId));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32(CharacterId);
    }
}
