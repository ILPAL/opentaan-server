using OpenTaan.Protocol.Mail;
using OpenTaan.Transport;

namespace OpenTaan.GameServer.Mail;

internal static class MailRules
{
    internal static uint? Postage(MailKind kind) => kind switch
    {
        MailKind.Normal => 100,
        MailKind.Love or MailKind.Battle => 200,
        _ => null,
    };

    internal static bool ValidText(string title, string body) =>
        title.Length <= 20 && body.Length <= 256 && !title.Contains('\0') && !body.Contains('\0')
        && IsUtf16(title) && IsUtf16(body);

    private static bool IsUtf16(string value)
    {
        for (var index = 0; index < value.Length; index++)
        {
            if (!char.IsSurrogate(value[index]))
            {
                continue;
            }

            if (!char.IsSurrogatePair(value, index))
            {
                return false;
            }

            index++;
        }

        return true;
    }

    internal static MailInfo Letter(uint id, uint sentAt, string sender, MailKind kind, string title, string body,
        MailState state = MailState.Unread, uint amount = 0) =>
        new(id, sentAt, sender, kind, title, body, amount == 0 ? 0u : 1u, state,
            amount == 0 ? [] : [new MailAttachGold(id, 0, amount)]);

    // The gold a letter carries: this server attaches gold only alone, as a letter's one attachment.
    internal static uint GoldOf(MailInfo letter) => letter.Attachments is [MailAttachGold attached] ? attached.Amount : 0;

    internal static bool Fits(IReadOnlyList<MailInfo> mailbox, MailInfo letter) =>
        (long)PcUpdateMail.EmptyBodySize + mailbox.Sum(entry => (long)entry.WireSize) + letter.WireSize
        <= TransportLimits.MaxEncryptedBody;

    internal static bool CanChange(MailState previous, MailState next) =>
        next == MailState.Deleted || (next == MailState.Read && previous == MailState.Unread);

    internal static MailClaim Claim(MailInfo? letter, uint? expiresAt, IReadOnlyList<uint> attachmentIds, uint now, uint gold)
    {
        if (letter is null || letter.State == MailState.Accepted)
        {
            return new(AcceptMailResult.Failed);
        }

        if (expiresAt is { } expiry && now >= expiry)
        {
            return new(AcceptMailResult.Expired);
        }

        if (attachmentIds.Count != 1 || letter.Attachments is not [MailAttachGold attached]
            || attachmentIds[0] != attached.AttachmentId
            || (ulong)gold + attached.Amount > uint.MaxValue)
        {
            return new(AcceptMailResult.Failed);
        }

        return new(AcceptMailResult.Accepted, gold + attached.Amount, letter.State == MailState.Unread);
    }
}
