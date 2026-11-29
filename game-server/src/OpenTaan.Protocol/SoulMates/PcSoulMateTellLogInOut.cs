using System.Buffers;

namespace OpenTaan.Protocol.SoulMates;

/// <summary>Updates the online state and location of a soul mate already known to the client.</summary>
[WireClass("PcSoulMate_TellLogInOut")]
public sealed record PcSoulMateTellLogInOut(uint MateId, string StatusText, string AuxText, bool IsOnline) : IPacket
{
    public static uint RegistryId => WireIdentity<PcSoulMateTellLogInOut>.RegistryId;

    public static PacketReadResult<PcSoulMateTellLogInOut> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var mateId = reader.ReadUInt32();
        var statusText = reader.ReadUtf16String();
        var auxText = reader.ReadUtf16String();
        var isOnline = reader.ReadBoolean();
        return reader.Finish(new PcSoulMateTellLogInOut(mateId, statusText, auxText, isOnline));
    }

    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32(MateId);
        writer.WriteUtf16String(StatusText);
        writer.WriteUtf16String(AuxText);
        writer.WriteBoolean(IsOnline);
    }
}
