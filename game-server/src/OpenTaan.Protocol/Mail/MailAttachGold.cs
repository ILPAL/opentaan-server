namespace OpenTaan.Protocol.Mail;

/// <summary>A gold attachment carried as a tagged object both in a letter and in a claim.</summary>
[WireClass("MailAttachGold")]
public sealed record MailAttachGold(uint AttachmentId, uint Parameter, uint Amount)
{
    private const byte AttachmentType = 103;

    public static uint RegistryId => WireIdentity<MailAttachGold>.RegistryId;

    public const int WireSize = sizeof(uint) * 4 + sizeof(byte);

    internal static MailAttachGold ReadFrom(ref PacketReader reader)
    {
        reader.ExpectRegistryId(RegistryId);
        var id = reader.ReadUInt32();
        if (reader.ReadByte() != AttachmentType)
        {
            reader.Fail(PacketError.UnexpectedValue);
        }

        var parameter = reader.ReadUInt32();
        var amount = reader.ReadUInt32();
        return new MailAttachGold(id, parameter, amount);
    }

    internal void WriteTo(PacketWriter writer)
    {
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32(AttachmentId);
        writer.WriteByte(AttachmentType);
        writer.WriteUInt32(Parameter);
        writer.WriteUInt32(Amount);
    }
}
