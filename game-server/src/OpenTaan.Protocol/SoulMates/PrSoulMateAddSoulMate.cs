using System.Buffers;

namespace OpenTaan.Protocol.SoulMates;

/// <summary>Acknowledges a request to invite a soul mate and clears the client's pending request.</summary>
[WireClass("PrSoulMate_AddSoulMate")]
public sealed record PrSoulMateAddSoulMate(byte ResultCode, string RelatedName) : IPacket
{
    public static uint RegistryId => WireIdentity<PrSoulMateAddSoulMate>.RegistryId;

    public static PacketReadResult<PrSoulMateAddSoulMate> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var resultCode = reader.ReadByte();
        var relatedName = reader.ReadUtf16String();
        return reader.Finish(new PrSoulMateAddSoulMate(resultCode, relatedName));
    }

    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(ResultCode);
        writer.WriteUtf16String(RelatedName);
    }
}
