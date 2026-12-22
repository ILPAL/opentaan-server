using System.Buffers;

namespace OpenTaan.Protocol.Mail;

/// <summary>Echoes the letter's attachment objects, of whatever class, when the player claims them.</summary>
[WireClass("PqAcceptMail")]
public sealed record PqAcceptMail(byte Slot, uint MailId, IReadOnlyList<MailAttachment> Attachments) : IPacket
{
    public static uint RegistryId => WireIdentity<PqAcceptMail>.RegistryId;

    public static PacketReadResult<PqAcceptMail> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var slot = reader.ReadByte();
        var mailId = reader.ReadUInt32();
        var attachments = reader.ReadList(MailAttachment.MinimumSize, MailAttachment.ReadAny);
        return reader.Finish(new PqAcceptMail(slot, mailId, attachments));
    }

    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(Slot);
        writer.WriteUInt32(MailId);
        writer.WriteList(Attachments, static (list, attachment) => attachment.WriteTo(list));
    }
}
