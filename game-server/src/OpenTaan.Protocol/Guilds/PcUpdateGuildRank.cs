using System.Buffers;

namespace OpenTaan.Protocol.Guilds;

/// <summary>Shows a player its guild's place among the guilds, and the points it has.</summary>
/// <remarks>
/// The client shows neither unless its own server file enables guild points.
/// </remarks>
/// <param name="Rank">The guild's place, from 1.</param>
/// <param name="Points">The guild's points.</param>
[WireClass("PcUpdateGuildRank")]
public sealed record PcUpdateGuildRank(uint Rank, uint Points) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PcUpdateGuildRank>.RegistryId;

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    public static PacketReadResult<PcUpdateGuildRank> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var rank = reader.ReadUInt32();
        var points = reader.ReadUInt32();
        return reader.Finish(new PcUpdateGuildRank(rank, points));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32(Rank);
        writer.WriteUInt32(Points);
    }
}
