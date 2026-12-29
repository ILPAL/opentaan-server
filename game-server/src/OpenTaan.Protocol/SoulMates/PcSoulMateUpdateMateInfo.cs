using System.Buffers;

namespace OpenTaan.Protocol.SoulMates;

/// <summary>Changes the status text (kind 0), level (kind 1), or preview stage (kind 2) of a known soul mate.</summary>
[WireClass("PcSoulMate_UpdateMateInfo")]
public sealed record PcSoulMateUpdateMateInfo(SoulMateInfo MateInfo, string StatusText, byte UpdateKind) : IPacket
{
    public static uint RegistryId => WireIdentity<PcSoulMateUpdateMateInfo>.RegistryId;

    public static PacketReadResult<PcSoulMateUpdateMateInfo> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var mate = SoulMateInfo.ReadFrom(ref reader);
        var statusText = reader.ReadUtf16String();
        var updateKind = reader.ReadByte();
        return reader.Finish(new PcSoulMateUpdateMateInfo(mate, statusText, updateKind));
    }

    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        MateInfo.WriteTo(writer);
        writer.WriteUtf16String(StatusText);
        writer.WriteByte(UpdateKind);
    }
}
