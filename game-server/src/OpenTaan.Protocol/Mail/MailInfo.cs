namespace OpenTaan.Protocol.Mail;

/// <summary>A letter as shown in the inbox, with its Unix timestamp in seconds.</summary>
[WireClass("MailInfo")]
public sealed record MailInfo(uint MailId, uint SentAt, string Sender, MailKind Kind, string Title, string Body,
    uint AttachmentInfo, MailState State, IReadOnlyList<MailAttachment> Attachments)
{
    public static uint RegistryId => WireIdentity<MailInfo>.RegistryId;

    // Type id, letter id, timestamp, three text lengths, attachment info and attachment count,
    // then the two one-byte fields. The text and attachment contents are extra.
    internal const int MinimumSize = sizeof(uint) * 8 + sizeof(byte) * 2;

    public int WireSize => MinimumSize + sizeof(char) * (Sender.Length + Title.Length + Body.Length)
        + Attachments.Sum(attachment => attachment.WireSize);

    internal static MailInfo ReadFrom(ref PacketReader reader)
    {
        reader.ExpectRegistryId(RegistryId);
        var id = reader.ReadUInt32();
        var sentAt = reader.ReadUInt32();
        var sender = reader.ReadUtf16String();
        var kind = (MailKind)reader.ReadByte();
        var title = reader.ReadUtf16String();
        var body = reader.ReadUtf16String();
        var attachmentInfo = reader.ReadUInt32();
        var state = (MailState)reader.ReadByte();
        var attachments = reader.ReadList(MailAttachment.MinimumSize, MailAttachment.ReadAny);
        return new MailInfo(id, sentAt, sender, kind, title, body, attachmentInfo, state, attachments);
    }

    internal void WriteTo(PacketWriter writer)
    {
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32(MailId);
        writer.WriteUInt32(SentAt);
        writer.WriteUtf16String(Sender);
        writer.WriteByte((byte)Kind);
        writer.WriteUtf16String(Title);
        writer.WriteUtf16String(Body);
        writer.WriteUInt32(AttachmentInfo);
        writer.WriteByte((byte)State);
        writer.WriteList(Attachments, static (list, attachment) => attachment.WriteTo(list));
    }
}
