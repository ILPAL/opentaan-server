using System.Buffers;

namespace OpenTaan.Protocol.Guilds;

/// <summary>The answer to <see cref="PqSetGuildMaster"/>, shown as a dialog.</summary>
/// <param name="Result">Whether the guild has its new master.</param>
[WireClass("PrSetGuildMaster")]
public sealed record PrSetGuildMaster(SetGuildMasterResult Result) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PrSetGuildMaster>.RegistryId;

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    public static PacketReadResult<PrSetGuildMaster> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var result = (SetGuildMasterResult)reader.ReadUInt32();
        return reader.Finish(new PrSetGuildMaster(result));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32((uint)Result);
    }
}
