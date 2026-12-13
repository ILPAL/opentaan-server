using System.Buffers;

namespace OpenTaan.Protocol.Mail;

/// <summary>Echoes the letter's attachment objects when the player accepts the gold.</summary>
[WireClass("PqAcceptMail")]
public sealed record PqAcceptMail(byte Slot, uint MailId, IReadOnlyList<MailAttachGold> Attachments) : IPacket
{
    public static uint RegistryId => WireIdentity<PqAcceptMail>.RegistryId;

    public static PacketReadResult<PqAcceptMail> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var slot = reader.ReadByte();
        var mailId = reader.ReadUInt32();
        var attachments = reader.ReadList(MailAttachGold.WireSize, MailAttachGold.ReadFrom);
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
