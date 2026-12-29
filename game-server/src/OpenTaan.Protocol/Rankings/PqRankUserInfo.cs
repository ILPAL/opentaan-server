using System.Buffers;

namespace OpenTaan.Protocol.Rankings;

/// <summary>Asks to see a character of the ranking, a moment after its row is picked or found.</summary>
/// <param name="CharacterId">The character, as its <see cref="UserRank"/> names it.</param>
[WireClass("PqRankUserInfo")]
public sealed record PqRankUserInfo(uint CharacterId) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PqRankUserInfo>.RegistryId;

    /// <summary>Reads a body the client sent.</summary>
    public static PacketReadResult<PqRankUserInfo> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var characterId = reader.ReadUInt32();
        return reader.Finish(new PqRankUserInfo(characterId));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32(CharacterId);
    }
}
