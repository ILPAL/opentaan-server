using System.Buffers;

namespace OpenTaan.Protocol.Agents;

/// <summary>The answer to <see cref="PqLoginAgent"/>. The client parses the reply and discards it.</summary>
[WireClass("PrLoginAgent")]
public sealed record PrLoginAgent(byte StatusCode, uint ResultValue) : IPacket
{
    public static uint RegistryId => WireIdentity<PrLoginAgent>.RegistryId;

    public static PacketReadResult<PrLoginAgent> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var statusCode = reader.ReadByte();
        var resultValue = reader.ReadUInt32();
        return reader.Finish(new PrLoginAgent(statusCode, resultValue));
    }

    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(StatusCode);
        writer.WriteUInt32(ResultValue);
    }
}
