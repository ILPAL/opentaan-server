using System.Buffers;

namespace OpenTaan.Protocol.SoulMates;

/// <summary>Shows the final result of a soul mate invitation in a dialog.</summary>
[WireClass("PcSoulMate_ResultAddSoulMate")]
public sealed record PcSoulMateResultAddSoulMate(string DialogArgument, byte ResultCode) : IPacket
{
    public static uint RegistryId => WireIdentity<PcSoulMateResultAddSoulMate>.RegistryId;

    public static PacketReadResult<PcSoulMateResultAddSoulMate> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var dialogArgument = reader.ReadUtf16String();
        var resultCode = reader.ReadByte();
        return reader.Finish(new PcSoulMateResultAddSoulMate(dialogArgument, resultCode));
    }

    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUtf16String(DialogArgument);
        writer.WriteByte(ResultCode);
    }
}
