using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Mail;
using OpenTaan.Protocol.Mail;
using OpenTaan.Transport;

namespace OpenTaan.Tests.Storage;

public abstract partial class CharacterStoreContract
{
    [Fact]
    public async Task PostageAndAnOfflineLetterAreKeptTogether()
    {
        var store = await NewStoreAsync();
        var (sender, recipient) = await TwoCharactersAsync(store);
        await store.KeepMatchAsync(MatchOf(Guid.NewGuid(), Paid(sender, 0, won: true, 0, 1_000)), Cancel);
        var mail = (IMailStore)store;
        var before = (await store.FindByIdAsync(sender, Cancel))!.Info.Gold;

        Assert.Equal(SendMailResult.RecipientNotFound,
            (await mail.SendLetterAsync(sender, "Unknown", MailKind.Normal, "Hello", "", 20, Cancel)).Result);
        Assert.Equal(SendMailResult.Invalid,
            (await mail.SendLetterAsync(sender, "Rồng", MailKind.System, "Hello", "", 20, Cancel)).Result);
        Assert.Equal(before, (await store.FindByIdAsync(sender, Cancel))!.Info.Gold);
        Assert.Empty(await mail.ReadMailboxAsync(recipient, Cancel));

        var sent = await mail.SendLetterAsync(sender, "RỒNG", MailKind.Love, "Chào", "Hi 🌟", 25, Cancel);
        Assert.Equal(new MailSend(SendMailResult.Sent, new(1002, recipient), before - 200), sent);
        var reopened = await ReopenAsync(store);
        Assert.Equal(before - 200, (await reopened.FindByIdAsync(sender, Cancel))!.Info.Gold);

        var inbox = (IMailStore)reopened;
        var letter = Assert.Single(await inbox.ReadMailboxAsync(recipient, Cancel));
        Assert.Equal(("Kimi", MailKind.Love, "Chào", "Hi 🌟", 25u, MailState.Unread),
            (letter.Sender, letter.Kind, letter.Title, letter.Body, letter.SentAt, letter.State));
        Assert.False((await inbox.ChangeMailStateAsync(sender, letter.MailId, MailState.Deleted, Cancel)).Changed);
        Assert.True((await inbox.ChangeMailStateAsync(recipient, letter.MailId, MailState.Read, Cancel)).Changed);
        Assert.False((await inbox.ChangeMailStateAsync(recipient, letter.MailId, MailState.Read, Cancel)).Changed);
        Assert.Equal(MailState.Read, Assert.Single(await inbox.ReadMailboxAsync(recipient, Cancel)).State);
        Assert.True((await inbox.ChangeMailStateAsync(recipient, letter.MailId, MailState.Deleted, Cancel)).Changed);
        Assert.Empty(await inbox.ReadMailboxAsync(recipient, Cancel));
    }

    [Fact]
    public async Task ConcurrentClaimsCreditGoldOnceAndAnExpiredLetterKeepsItsState()
    {
        var store = await NewStoreAsync();
        var (recipient, other) = await TwoCharactersAsync(store);
        var mail = (IMailStore)store;
        var before = (await store.FindByIdAsync(recipient, Cancel))!.Info.Gold;
        Assert.NotNull(await mail.DeliverGoldAsync(recipient, "Your gold", "", 125, 20, 30, Cancel));
        var letter = Assert.Single(await mail.ReadMailboxAsync(recipient, Cancel));
        var attachment = Assert.Single(letter.Attachments);

        Assert.Equal(AcceptMailResult.Expired,
            (await mail.ClaimGoldAsync(recipient, letter.MailId, [attachment.AttachmentId], 30, Cancel)).Result);
        Assert.Equal(AcceptMailResult.Failed,
            (await mail.ClaimGoldAsync(other, letter.MailId, [attachment.AttachmentId], 29, Cancel)).Result);
        Assert.Equal(AcceptMailResult.Failed,
            (await mail.ClaimGoldAsync(recipient, letter.MailId, [attachment.AttachmentId, attachment.AttachmentId], 29, Cancel)).Result);
        Assert.Equal(MailState.Unread, Assert.Single(await mail.ReadMailboxAsync(recipient, Cancel)).State);

        var claims = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => Task.Run(async () => await mail.ClaimGoldAsync(recipient, letter.MailId, [attachment.AttachmentId], 29, Cancel), Cancel)));
        Assert.Single(claims, claim => claim == new MailClaim(AcceptMailResult.Accepted, before + 125, RefreshUnread: true));
        Assert.Equal(7, claims.Count(claim => claim.Result == AcceptMailResult.Failed));

        var reopened = await ReopenAsync(store);
        Assert.Equal(before + 125, (await reopened.FindByIdAsync(recipient, Cancel))!.Info.Gold);
        Assert.Equal(MailState.Accepted, Assert.Single(await ((IMailStore)reopened).ReadMailboxAsync(recipient, Cancel)).State);
    }

    [Fact]
    public async Task AFullInboxRefusesDeliveryWithoutChargingPostage()
    {
        var store = await NewStoreAsync();
        var (sender, recipient) = await TwoCharactersAsync(store);
        await store.KeepMatchAsync(MatchOf(Guid.NewGuid(), Paid(sender, 0, won: true, 0, 1_000)), Cancel);
        var mail = (IMailStore)store;
        var title = new string('x', 20);
        var body = new string('x', 256);
        const int largestSystemLetter = 615; // Object fields, "System", both strings, and one gold attachment.
        var capacity = (TransportLimits.MaxEncryptedBody - PcUpdateMail.EmptyBodySize) / largestSystemLetter;
        for (var index = 0; index < capacity; index++)
        {
            Assert.NotNull(await mail.DeliverGoldAsync(recipient, title, body, 1, 20, null, Cancel));
        }

        var before = (await store.FindByIdAsync(sender, Cancel))!.Info.Gold;
        Assert.Null(await mail.DeliverGoldAsync(recipient, title, body, 1, 20, null, Cancel));
        Assert.Equal(SendMailResult.Failed,
            (await mail.SendLetterAsync(sender, "Rồng", MailKind.Normal, title, body, 21, Cancel)).Result);
        Assert.Equal(before, (await store.FindByIdAsync(sender, Cancel))!.Info.Gold);

        var letters = await mail.ReadMailboxAsync(recipient, Cancel);
        Assert.Equal(capacity, letters.Count);
        Assert.Equal(largestSystemLetter, letters[0].WireSize);
        Assert.True((await mail.ChangeMailStateAsync(recipient, letters[0].MailId, MailState.Deleted, Cancel)).RefreshUnread);
        Assert.Equal(SendMailResult.Sent,
            (await mail.SendLetterAsync(sender, "Rồng", MailKind.Normal, title, body, 21, Cancel)).Result);
    }
}
