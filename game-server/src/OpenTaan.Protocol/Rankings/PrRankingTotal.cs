using System.Buffers;

namespace OpenTaan.Protocol.Rankings;

/// <summary>The answer to <see cref="PqRankingTotal"/>: how many pages the ranking has.</summary>
/// <remarks>
/// The client shows the number after that of the page it is on, and goes by it when it is told
/// to go on by one page or by ten.
/// </remarks>
/// <param name="Kind">The ranking, as asked.</param>
/// <param name="Pages">Its pages, of <see cref="PrGetUserRanking.MostRows"/> rows each.</param>
[WireClass("PrRankingTotal")]
public sealed record PrRankingTotal(RankingKind Kind, uint Pages) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PrRankingTotal>.RegistryId;

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    public static PacketReadResult<PrRankingTotal> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var kind = (RankingKind)reader.ReadUInt32();
        var pages = reader.ReadUInt32();
        return reader.Finish(new PrRankingTotal(kind, pages));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32((uint)Kind);
        writer.WriteUInt32(Pages);
    }
}
