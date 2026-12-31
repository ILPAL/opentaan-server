namespace OpenTaan.Protocol.Mail;

/// <summary>An item attached to a letter.</summary>
/// <param name="AttachmentId">The attachment's id, which the claim sends back.</param>
/// <param name="Parameter">Meaning not established yet.</param>
/// <param name="ItemId">What it is, looked up in the client's game data.</param>
/// <param name="Quantity">How many.</param>
/// <param name="Days">For how many days the item lasts, which the client shows with it, or 0 for no limit.</param>
/// <param name="Variant1">The first variant, such as a colour.</param>
/// <param name="Variant2">The second variant.</param>
/// <param name="Variant3">The third variant.</param>
[WireClass("MailAttachItem")]
public sealed record MailAttachItem(
    uint AttachmentId,
    uint Parameter,
    uint ItemId,
    ushort Quantity,
    ushort Days,
    ushort Variant1,
    ushort Variant2,
    ushort Variant3) : MailAttachment(AttachmentId, Parameter)
{
    /// <summary>The type byte every item attachment carries.</summary>
    private const byte AttachmentType = 102;

    /// <summary>The bytes one occupies, its id included: every field has a fixed size.</summary>
    internal const int Size = (sizeof(uint) * 4) + sizeof(byte) + (5 * sizeof(ushort));

    /// <summary>The id that leads it, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<MailAttachItem>.RegistryId;

    /// <inheritdoc/>
    public override int WireSize => Size;

    internal static MailAttachItem ReadFrom(ref PacketReader reader)
    {
        reader.ExpectRegistryId(RegistryId);
        var id = reader.ReadUInt32();
        if (reader.ReadByte() != AttachmentType)
        {
            reader.Fail(PacketError.UnexpectedValue);
        }

        return new MailAttachItem(
            id,
            reader.ReadUInt32(),
            reader.ReadUInt32(),
            reader.ReadUInt16(),
            reader.ReadUInt16(),
            reader.ReadUInt16(),
            reader.ReadUInt16(),
            reader.ReadUInt16());
    }

    internal override void WriteTo(PacketWriter writer)
    {
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32(AttachmentId);
        writer.WriteByte(AttachmentType);
        writer.WriteUInt32(Parameter);
        writer.WriteUInt32(ItemId);
        writer.WriteUInt16(Quantity);
        writer.WriteUInt16(Days);
        writer.WriteUInt16(Variant1);
        writer.WriteUInt16(Variant2);
        writer.WriteUInt16(Variant3);
    }
}
