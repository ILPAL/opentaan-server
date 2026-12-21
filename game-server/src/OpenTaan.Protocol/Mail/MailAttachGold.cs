namespace OpenTaan.Protocol.Mail;

/// <summary>Gold attached to a letter.</summary>
/// <param name="AttachmentId">The attachment's id, which the claim sends back.</param>
/// <param name="Parameter">Meaning not established yet. Servers have sent 0.</param>
/// <param name="Amount">The gold.</param>
[WireClass("MailAttachGold")]
public sealed record MailAttachGold(uint AttachmentId, uint Parameter, uint Amount) : MailAttachment(AttachmentId, Parameter)
{
    /// <summary>The type byte every gold attachment carries.</summary>
    private const byte AttachmentType = 103;

    /// <summary>The bytes one occupies, its id included: every field has a fixed size.</summary>
    internal const int Size = (sizeof(uint) * 4) + sizeof(byte);

    /// <summary>The id that leads it, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<MailAttachGold>.RegistryId;

    /// <inheritdoc/>
    public override int WireSize => Size;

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

    internal override void WriteTo(PacketWriter writer)
    {
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32(AttachmentId);
        writer.WriteByte(AttachmentType);
        writer.WriteUInt32(Parameter);
        writer.WriteUInt32(Amount);
    }
}
