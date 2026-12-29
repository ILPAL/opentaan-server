using System.Buffers;

namespace OpenTaan.Protocol.Rankings;

/// <summary>The answer to <see cref="PqGetUserRank"/>: the character's own row, and the page it is on.</summary>
/// <remarks>
/// The client shows the row's place alone, and then asks for the page: this one, or the first
/// when the row has no place. It takes the row without checking that there is one, so a
/// character that is not ranked needs a row too, at <see cref="UserRank.NotRanked"/>.
/// </remarks>
/// <param name="Field10">A value nothing in the client reads.</param>
/// <param name="Row">The character's row.</param>
/// <param name="Page">The page the row is on, from 0.</param>
[WireClass("PrGetUserRank")]
public sealed record PrGetUserRank(uint Field10, UserRank Row, uint Page) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PrGetUserRank>.RegistryId;

    /// <summary>The character's row.</summary>
    public UserRank Row { get; } = Row ?? throw new ArgumentNullException(nameof(Row));

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    public static PacketReadResult<PrGetUserRank> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var field10 = reader.ReadUInt32();
        var row = UserRank.ReadFrom(ref reader);
        var page = reader.ReadUInt32();
        return reader.Finish(new PrGetUserRank(field10, row, page));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32(Field10);
        Row.WriteTo(writer);
        writer.WriteUInt32(Page);
    }
}
