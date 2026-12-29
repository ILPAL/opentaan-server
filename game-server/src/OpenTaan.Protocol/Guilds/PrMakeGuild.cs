using System.Buffers;

namespace OpenTaan.Protocol.Guilds;

/// <summary>The answer to <see cref="PqMakeGuild"/>, shown as a dialog.</summary>
/// <remarks>
/// It carries nothing of the guild itself, which <see cref="PcUpdateGuild"/> brings.
/// </remarks>
/// <param name="Result">Whether the guild was founded, and if not, why.</param>
[WireClass("PrMakeGuild")]
public sealed record PrMakeGuild(MakeGuildResult Result) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PrMakeGuild>.RegistryId;

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    public static PacketReadResult<PrMakeGuild> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var result = (MakeGuildResult)reader.ReadUInt32();
        return reader.Finish(new PrMakeGuild(result));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32((uint)Result);
    }
}
