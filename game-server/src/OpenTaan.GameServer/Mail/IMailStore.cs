using OpenTaan.Protocol.Mail;

namespace OpenTaan.GameServer.Mail;

/// <summary>Keeps mail and commits postage or a gold claim together with its letter.</summary>
public interface IMailStore
{
    ValueTask<IReadOnlyList<MailInfo>> ReadMailboxAsync(uint ownerId, CancellationToken cancellationToken);

    ValueTask<MailSend> SendLetterAsync(uint senderId, string recipient, MailKind kind, string title, string body,
        uint sentAt, CancellationToken cancellationToken);

    ValueTask<MailRecipient?> DeliverGoldAsync(uint ownerId, string title, string body, uint amount,
        uint sentAt, uint? expiresAt, CancellationToken cancellationToken);

    ValueTask<MailChange> ChangeMailStateAsync(uint ownerId, uint mailId, MailState state,
        CancellationToken cancellationToken);

    ValueTask<MailClaim> ClaimGoldAsync(uint ownerId, uint mailId, IReadOnlyList<uint> attachmentIds, uint now,
        CancellationToken cancellationToken);
}

/// <summary>The account and character of a delivered letter's owner.</summary>
public readonly record struct MailRecipient(uint AccountId, uint CharacterId);

/// <summary>The result of sending a player letter and, on success, the sender's new gold.</summary>
public readonly record struct MailSend(SendMailResult Result, MailRecipient? Recipient = null, uint Gold = 0);

/// <summary>Whether the letter changed and the client's unread count needs a snapshot.</summary>
public readonly record struct MailChange(bool Changed, bool RefreshUnread = false);

/// <summary>The result of a gold claim and, on success, the owner's new gold.</summary>
public readonly record struct MailClaim(AcceptMailResult Result, uint Gold = 0, bool RefreshUnread = false);
