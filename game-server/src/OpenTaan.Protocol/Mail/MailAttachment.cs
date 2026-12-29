namespace OpenTaan.Protocol.Mail;

/// <summary>Something attached to a letter: gold or an item, each a class of its own on the wire.</summary>
/// <remarks>
/// Every attachment starts with the same three fields: its id, a type byte its class
/// fixes, and a parameter. A list of them may hold both classes in any order, both in a
/// letter and in the claim that echoes the letter's list, so each element is read by the
/// class its own id names.
/// </remarks>
/// <param name="AttachmentId">The attachment's id, which the claim sends back.</param>
/// <param name="Parameter">Meaning not established yet. Servers have sent 0.</param>
public abstract record MailAttachment(uint AttachmentId, uint Parameter)
{
    /// <summary>The fewest bytes one can occupy: a gold attachment's.</summary>
    internal const int MinimumSize = MailAttachGold.Size;

    /// <summary>The bytes it occupies, its id included.</summary>
    public abstract int WireSize { get; }

    internal static MailAttachment ReadAny(ref PacketReader reader)
    {
        // The id is looked at on a copy of the reader, which leaves the reader where it is
        // for the class that reads the whole attachment. Gold refuses any other id.
        var ahead = reader;
        return ahead.ReadUInt32() == MailAttachItem.RegistryId
            ? MailAttachItem.ReadFrom(ref reader)
            : MailAttachGold.ReadFrom(ref reader);
    }

    internal abstract void WriteTo(PacketWriter writer);
}
