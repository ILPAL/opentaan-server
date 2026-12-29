using System.Buffers;

namespace OpenTaan.Protocol.Mail;

/// <summary>Reports the outcome of sending a letter.</summary>
[WireClass("PrSendMail")]
public sealed record PrSendMail(byte Slot, SendMailResult Result) : IPacket
{
    public static uint RegistryId => WireIdentity<PrSendMail>.RegistryId;

    public static PacketReadResult<PrSendMail> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var slot = reader.ReadByte();
        var result = (SendMailResult)reader.ReadByte();
        return reader.Finish(new PrSendMail(slot, result));
    }

    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(Slot);
        writer.WriteByte((byte)Result);
    }
}
