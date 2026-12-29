using System.Buffers;

namespace OpenTaan.Protocol.Rankings;

/// <summary>The answer to a <see cref="PqUserRankingSearch"/> for a team.</summary>
/// <remarks>
/// As in <see cref="PrUserRankingSearch"/>, the row is one of the page the client has, here of
/// the teams' ranking, and the client does not check that the page has it.
/// </remarks>
/// <param name="Result">Whether the team was found, and if not, why.</param>
/// <param name="Row">The row it is in, from 0 at the top of the page. Read only when it was found.</param>
[WireClass("PrTeamRankingSearch")]
public sealed record PrTeamRankingSearch(RankingSearchResult Result, byte Row) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PrTeamRankingSearch>.RegistryId;

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    public static PacketReadResult<PrTeamRankingSearch> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var result = (RankingSearchResult)reader.ReadByte();
        var row = reader.ReadByte();
        return reader.Finish(new PrTeamRankingSearch(result, row));
    }

    /// <summary>Writes the body.</summary>
    /// <exception cref="InvalidOperationException"><see cref="Result"/> is not one the enum names.</exception>
    public void Write(IBufferWriter<byte> destination)
    {
        DialogStatus.EnsureKnown(Result);

        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte((byte)Result);
        writer.WriteByte(Row);
    }
}
