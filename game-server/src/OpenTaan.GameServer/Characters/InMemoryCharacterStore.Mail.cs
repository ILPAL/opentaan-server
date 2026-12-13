using OpenTaan.GameServer.Mail;
using OpenTaan.Protocol.Mail;

namespace OpenTaan.GameServer.Characters;

public sealed partial class InMemoryCharacterStore : IMailStore
{
    private readonly Dictionary<uint, Dictionary<uint, (MailInfo Letter, uint? ExpiresAt)>> _mailboxes = [];
    private ulong _nextMailId = 1;

    public ValueTask<IReadOnlyList<MailInfo>> ReadMailboxAsync(uint ownerId, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            return ValueTask.FromResult<IReadOnlyList<MailInfo>>(LettersOf(ownerId));
        }
    }

    public ValueTask<MailSend> SendLetterAsync(uint senderId, string recipient, MailKind kind, string title, string body,
        uint sentAt, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            if (!_characters.TryGetValue(senderId, out var sender)
                || MailRules.Postage(kind) is not { } postage || !MailRules.ValidText(title, body))
            {
                return ValueTask.FromResult(new MailSend(SendMailResult.Invalid));
            }

            if (!CharacterNames.IsValid(recipient) || FindByName(recipient) is not { } target)
            {
                return ValueTask.FromResult(new MailSend(SendMailResult.RecipientNotFound));
            }

            if (sender.Info.Gold < postage)
            {
                return ValueTask.FromResult(new MailSend(SendMailResult.InsufficientGold));
            }

            var letter = MailRules.Letter(0, sentAt, sender.Name, kind, title, body);
            if (!KeepLetter(target.CharacterId, letter, null))
            {
                return ValueTask.FromResult(new MailSend(SendMailResult.Failed));
            }

            var gold = sender.Info.Gold - postage;
            SetGold(sender, gold);
            return ValueTask.FromResult(new MailSend(SendMailResult.Sent, new(target.AccountId, target.CharacterId), gold));
        }
    }

    public ValueTask<MailRecipient?> DeliverGoldAsync(uint ownerId, string title, string body, uint amount,
        uint sentAt, uint? expiresAt, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            if (!_characters.TryGetValue(ownerId, out var owner) || amount == 0 || !MailRules.ValidText(title, body)
                || !KeepLetter(ownerId, MailRules.Letter(0, sentAt, "System", MailKind.System, title, body, amount: amount), expiresAt))
            {
                return ValueTask.FromResult<MailRecipient?>(null);
            }

            return ValueTask.FromResult<MailRecipient?>(new(owner.AccountId, ownerId));
        }
    }

    public ValueTask<MailChange> ChangeMailStateAsync(uint ownerId, uint mailId, MailState state,
        CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            if (!_mailboxes.TryGetValue(ownerId, out var mailbox) || !mailbox.TryGetValue(mailId, out var row)
                || !MailRules.CanChange(row.Letter.State, state))
            {
                return ValueTask.FromResult(default(MailChange));
            }

            if (state == MailState.Deleted)
            {
                mailbox.Remove(mailId);
            }
            else
            {
                mailbox[mailId] = (row.Letter with { State = state }, row.ExpiresAt);
            }

            return ValueTask.FromResult(new MailChange(true, state == MailState.Deleted && row.Letter.State == MailState.Unread));
        }
    }

    public ValueTask<MailClaim> ClaimGoldAsync(uint ownerId, uint mailId, IReadOnlyList<uint> attachmentIds, uint now,
        CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            if (!_characters.TryGetValue(ownerId, out var owner) || !_mailboxes.TryGetValue(ownerId, out var mailbox)
                || !mailbox.TryGetValue(mailId, out var row))
            {
                return ValueTask.FromResult(new MailClaim(AcceptMailResult.Failed));
            }

            var claim = MailRules.Claim(row.Letter, row.ExpiresAt, attachmentIds, now, owner.Info.Gold);
            if (claim.Result == AcceptMailResult.Accepted)
            {
                SetGold(owner, claim.Gold);
                mailbox[mailId] = (row.Letter with { State = MailState.Accepted }, row.ExpiresAt);
            }

            return ValueTask.FromResult(claim);
        }
    }

    private MailInfo[] LettersOf(uint ownerId) =>
        _mailboxes.TryGetValue(ownerId, out var mailbox)
            ? [.. mailbox.Values.Select(row => row.Letter).OrderByDescending(letter => letter.SentAt)
                .ThenByDescending(letter => letter.MailId)]
            : [];

    private bool KeepLetter(uint ownerId, MailInfo letter, uint? expiresAt)
    {
        if (_nextMailId > uint.MaxValue || !MailRules.Fits(LettersOf(ownerId), letter))
        {
            return false;
        }

        if (!_mailboxes.TryGetValue(ownerId, out var mailbox))
        {
            _mailboxes[ownerId] = mailbox = [];
        }

        var id = (uint)_nextMailId++;
        mailbox.Add(id, (MailRules.Letter(id, letter.SentAt, letter.Sender, letter.Kind, letter.Title, letter.Body,
            amount: letter.Attachments.Count == 0 ? 0 : letter.Attachments[0].Amount), expiresAt));
        return true;
    }

    private void SetGold(Character owner, uint gold) =>
        _characters[owner.CharacterId] = owner with { Info = owner.Info with { Gold = gold } };
}
