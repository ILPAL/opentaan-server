using System.Buffers;

namespace OpenTaan.Protocol.Rankings;

/// <summary>The answer to a <see cref="PqUserRankingSearch"/> for a character.</summary>
/// <remarks>
/// It names a row of the page the client has, so send the <see cref="PrGetUserRanking"/> the
/// character is on first. The client marks the row and asks to see its character, without
/// checking that the page has that row: a client told of a row past the page's end fails.
/// </remarks>
/// <param name="Result">Whether the character was found, and if not, why.</param>
/// <param name="Row">The row it is in, from 0 at the top of the page. Read only when it was found.</param>
[WireClass("PrUserRankingSearch")]
public sealed record PrUserRankingSearch(RankingSearchResult Result, byte Row) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PrUserRankingSearch>.RegistryId;

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    public static PacketReadResult<PrUserRankingSearch> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var result = (RankingSearchResult)reader.ReadByte();
        var row = reader.ReadByte();
        return reader.Finish(new PrUserRankingSearch(result, row));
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
