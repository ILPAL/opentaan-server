using System.Buffers;

namespace OpenTaan.Protocol.Guilds;

/// <summary>The answer to <see cref="PqSetGuildMessage"/>, whatever became of the request.</summary>
/// <remarks>
/// It has no way to refuse, but must be sent all the same: until it is, the client sends no
/// request about guilds. The new notice comes in <see cref="PcUpdateGuildMessage"/>.
/// </remarks>
[WireClass("PrSetGuildMessage")]
public sealed record PrSetGuildMessage : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PrSetGuildMessage>.RegistryId;

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    public static PacketReadResult<PrSetGuildMessage> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        return reader.Finish(new PrSetGuildMessage());
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
    }
}
