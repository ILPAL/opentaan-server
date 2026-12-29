using System.Buffers;

namespace OpenTaan.Protocol.Rankings;

/// <summary>Asks for a page of the ranking of characters.</summary>
/// <remarks>
/// The client does not keep to the pages there are: going on from the last page asks for the one after it.
/// </remarks>
/// <param name="Page">The page, from 0, or <see cref="LastPage"/>.</param>
[WireClass("PqGetUserRanking")]
public sealed record PqGetUserRanking(uint Page) : IPacket
{
    /// <summary>Asks for the last page, whichever that is.</summary>
    public const uint LastPage = uint.MaxValue;

    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PqGetUserRanking>.RegistryId;

    /// <summary>Reads a body the client sent.</summary>
    public static PacketReadResult<PqGetUserRanking> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var page = reader.ReadUInt32();
        return reader.Finish(new PqGetUserRanking(page));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32(Page);
    }
}
