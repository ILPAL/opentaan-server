using System.Buffers;

namespace OpenTaan.Protocol.Mail;

/// <summary>Sends a letter from a selected account slot.</summary>
[WireClass("PqSendMail")]
public sealed record PqSendMail(byte Slot, string Recipient, string Title, string Body, MailKind Kind) : IPacket
{
    public static uint RegistryId => WireIdentity<PqSendMail>.RegistryId;

    public static PacketReadResult<PqSendMail> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var slot = reader.ReadByte();
        var recipient = reader.ReadUtf16String();
        var title = reader.ReadUtf16String();
        var message = reader.ReadUtf16String();
        var kind = (MailKind)reader.ReadByte();
        return reader.Finish(new PqSendMail(slot, recipient, title, message, kind));
    }

    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(Slot);
        writer.WriteUtf16String(Recipient);
        writer.WriteUtf16String(Title);
        writer.WriteUtf16String(Body);
        writer.WriteByte((byte)Kind);
    }
}
