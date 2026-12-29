using System.Buffers;

namespace OpenTaan.Protocol.Guilds;

/// <summary>Tells a player that points were added to its guild, as a chat line.</summary>
/// <remarks>
/// The client shows it only when its own server file enables guild points. The guild's new total
/// comes in <see cref="PcUpdateGuildRank"/>.
/// </remarks>
/// <param name="Field10">A value nothing in the client reads.</param>
/// <param name="Points">The points added.</param>
[WireClass("PcAffectGP")]
public sealed record PcAffectGP(byte Field10, uint Points) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PcAffectGP>.RegistryId;

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    public static PacketReadResult<PcAffectGP> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var field10 = reader.ReadByte();
        var points = reader.ReadUInt32();
        return reader.Finish(new PcAffectGP(field10, points));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(Field10);
        writer.WriteUInt32(Points);
    }
}
