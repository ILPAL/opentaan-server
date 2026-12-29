using System.Buffers;

namespace OpenTaan.Protocol.Rankings;

/// <summary>Searches a ranking, for a character or a team, by name or by place.</summary>
/// <remarks>
/// The client sends this one for teams too. A search for a character is answered with
/// <see cref="PrUserRankingSearch"/>, and one for a team with <see cref="PrTeamRankingSearch"/>.
/// </remarks>
/// <param name="By">What the search goes by.</param>
/// <param name="Place">The place to find, never 0. In a search by name the client leaves it as it happens to be.</param>
/// <param name="Name">The name to find, as the player typed it; empty in a search by place.</param>
[WireClass("PqUserRankingSearch")]
public sealed record PqUserRankingSearch(RankingSearchBy By, uint Place, string Name) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PqUserRankingSearch>.RegistryId;

    /// <summary>The name to find, as the player typed it; empty in a search by place.</summary>
    public string Name { get; } = Name ?? throw new ArgumentNullException(nameof(Name));

    /// <summary>Reads a body the client sent.</summary>
    public static PacketReadResult<PqUserRankingSearch> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var by = (RankingSearchBy)reader.ReadByte();
        var place = reader.ReadUInt32();
        var name = reader.ReadUtf16String();
        return reader.Finish(new PqUserRankingSearch(by, place, name));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte((byte)By);
        writer.WriteUInt32(Place);
        writer.WriteUtf16String(Name);
    }
}
