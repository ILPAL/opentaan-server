using System.Buffers;

namespace OpenTaan.Protocol.Mail;

/// <summary>Reports the outcome of claiming a letter’s attachments.</summary>
[WireClass("PrAcceptMail")]
public sealed record PrAcceptMail(byte Slot, AcceptMailResult Result, uint MailId) : IPacket
{
    public static uint RegistryId => WireIdentity<PrAcceptMail>.RegistryId;

    public static PacketReadResult<PrAcceptMail> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var slot = reader.ReadByte();
        var result = (AcceptMailResult)reader.ReadUInt32();
        var mailId = reader.ReadUInt32();
        return reader.Finish(new PrAcceptMail(slot, result, mailId));
    }

    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(Slot);
        writer.WriteUInt32((uint)Result);
        writer.WriteUInt32(MailId);
    }
}
