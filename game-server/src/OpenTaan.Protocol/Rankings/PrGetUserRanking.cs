using System.Buffers;

namespace OpenTaan.Protocol.Rankings;

/// <summary>A page of the ranking of characters: the answer to <see cref="PqGetUserRanking"/>.</summary>
/// <remarks>
/// <para>
/// The client has room for <see cref="MostRows"/> rows and does not check that a page keeps to
/// it, so a page of more can be neither built nor read.
/// </para>
/// <para>
/// A page takes the client back to the tab of the characters, whichever tab it is on.
/// </para>
/// </remarks>
/// <param name="Page">The page this is, from 0. The client shows it, counted from 1, and goes on from it.</param>
/// <param name="Rows">Its rows, in order of place.</param>
[WireClass("PrGetUserRanking")]
public sealed record PrGetUserRanking(uint Page, IReadOnlyList<UserRank> Rows) : IPacket
{
    /// <summary>The most rows a page has.</summary>
    public const int MostRows = 10;

    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PrGetUserRanking>.RegistryId;

    /// <summary>Its rows, in order of place.</summary>
    public IReadOnlyList<UserRank> Rows { get; } =
        (Rows ?? throw new ArgumentNullException(nameof(Rows))).Count <= MostRows
            ? Rows
            : throw new ArgumentException($"The client has room for {MostRows} rows.", nameof(Rows));

    /// <summary>Whether both are the same page, with the same rows in the same order.</summary>
    public bool Equals(PrGetUserRanking? other) => other is not null && Page == other.Page && Rows.SequenceEqual(other.Rows);

    /// <summary>A hash of the page and every row, consistent with <see cref="Equals(PrGetUserRanking)"/>.</summary>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Page);
        foreach (var row in Rows)
        {
            hash.Add(row);
        }

        return hash.ToHashCode();
    }

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    public static PacketReadResult<PrGetUserRanking> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var page = reader.ReadUInt32();
        var rows = reader.ReadList(UserRank.MinimumSize, UserRank.ReadFrom);
        if (rows.Length > MostRows)
        {
            reader.Fail(PacketError.UnexpectedValue);
            rows = [];
        }

        return reader.Finish(new PrGetUserRanking(page, rows));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32(Page);
        writer.WriteList(Rows, static (list, row) => row.WriteTo(list));
    }
}
