using System.Runtime.CompilerServices;
using OpenTaan.GameServer.Matches;
using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol.Characters;
using OpenTaan.Protocol.Mail;

namespace OpenTaan.GameServer.Mail;

/// <summary>Accepts mail actions and publishes character inboxes on the game connection.</summary>
public sealed partial class MailSystem(IMailStore store, LoggedInAccounts accounts, MatchPayouts payouts,
    TimeProvider time, ILogger<MailSystem> logger)
{
    private readonly ConditionalWeakTable<ClientSession, MailboxSubscription> _subscriptions = new();

    public async ValueTask SendLetterAsync(ClientSession session, PqSendMail request, CancellationToken cancellationToken)
    {
        if (CharacterAt(session, request.Slot) is not { } senderId)
        {
            session.Send(new PrSendMail(request.Slot, SendMailResult.Invalid));
            return;
        }

        var sent = await payouts.InProgressOrderAsync(async () =>
        {
            var result = await TryStoreAsync(() => store.SendLetterAsync(senderId, request.Recipient.Trim(),
                request.Kind, request.Title, request.Body, Now(), cancellationToken), new MailSend(SendMailResult.Failed),
                senderId, cancellationToken).ConfigureAwait(false);
            session.Send(new PrSendMail(request.Slot, result.Result));
            if (result.Result == SendMailResult.Sent)
            {
                session.Send(PcUpdateMoney.GoldOf(request.Slot, result.Gold));
            }

            return result;
        }, cancellationToken).ConfigureAwait(false);

        if (sent.Recipient is { } recipient)
        {
            await NotifyAsync(recipient).ConfigureAwait(false);
        }
    }

    public async ValueTask ChangeStateAsync(ClientSession session, PqSetMailState request, CancellationToken cancellationToken)
    {
        var owner = CharacterAt(session, request.Slot);
        var change = owner is { } ownerId && request.State is MailState.Read or MailState.Deleted
            ? await TryStoreAsync(() => store.ChangeMailStateAsync(ownerId, request.MailId, request.State, cancellationToken),
                default, ownerId, cancellationToken).ConfigureAwait(false)
            : default;

        session.Send(new PrSetMailState(request.Slot, request.MailId, request.State, change.Changed));
        if (change.RefreshUnread && owner is { } characterId)
        {
            await RefreshAsync(session, characterId, cancellationToken).ConfigureAwait(false);
        }
    }

    public async ValueTask ClaimGoldAsync(ClientSession session, PqAcceptMail request, CancellationToken cancellationToken)
    {
        if (CharacterAt(session, request.Slot) is not { } owner || request.Attachments.Count != 1)
        {
            session.Send(new PrAcceptMail(request.Slot, AcceptMailResult.Failed, request.MailId));
            return;
        }

        // The client echoes all attachment fields. The store awards the amount it kept.
        uint[] attachmentIds = [request.Attachments[0].AttachmentId];
        var claim = await payouts.InProgressOrderAsync(async () =>
        {
            var result = await TryStoreAsync(() => store.ClaimGoldAsync(owner, request.MailId, attachmentIds, Now(), cancellationToken),
                new MailClaim(AcceptMailResult.Failed), owner, cancellationToken).ConfigureAwait(false);
            session.Send(new PrAcceptMail(request.Slot, result.Result, request.MailId));
            if (result.Result == AcceptMailResult.Accepted)
            {
                session.Send(PcUpdateMoney.GoldOf(request.Slot, result.Gold));
            }

            return result;
        }, cancellationToken).ConfigureAwait(false);

        if (claim.RefreshUnread)
        {
            await RefreshAsync(session, owner, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Delivers a server-issued gold letter, including to a character who is offline.</summary>
    public async ValueTask<bool> DeliverGoldAsync(uint ownerId, string title, string body, uint amount,
        DateTimeOffset? expiresAt, CancellationToken cancellationToken)
    {
        var recipient = await store.DeliverGoldAsync(ownerId, title, body, amount, Now(),
            expiresAt is { } expiry ? checked((uint)expiry.ToUnixTimeSeconds()) : null, cancellationToken).ConfigureAwait(false);
        if (recipient is not { } owner)
        {
            return false;
        }

        await NotifyAsync(owner).ConfigureAwait(false);
        return true;
    }

    // The game connection supplies the inbox. The agent login tells us when the
    // client has finished the first lobby bootstrap. An existing agent stays ready
    // when the same selection comes back from a room or changes channel.
    internal ValueTask EnteredLobbyAsync(ClientSession session, CancellationToken cancellationToken) =>
        SyncAsync(session, session.SelectedCharacterIds, atLobby: true, cancellationToken);

    internal ValueTask AgentReadyAsync(ClientSession session, IReadOnlyList<uint> selection, CancellationToken cancellationToken) =>
        SyncAsync(session, selection, atLobby: false, cancellationToken);

    private async ValueTask SyncAsync(ClientSession session, IReadOnlyList<uint> selection, bool atLobby,
        CancellationToken cancellationToken)
    {
        var subscription = _subscriptions.GetValue(session, static _ => new MailboxSubscription());
        await subscription.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (session.IsClosing || !ReferenceEquals(session.SelectedCharacterIds, selection))
            {
                return;
            }

            if (atLobby)
            {
                subscription.LobbySelection = selection;
            }
            else
            {
                subscription.AgentSelection = selection;
            }

            if (subscription.IsReady(selection))
            {
                for (var slot = 0; slot < selection.Count; slot++)
                {
                    await SendMailboxAsync(session, selection, (byte)slot, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            subscription.Gate.Release();
        }
    }

    private async ValueTask NotifyAsync(MailRecipient recipient)
    {
        var session = accounts.HolderOf(recipient.AccountId);
        if (session is null || session.IsClosing)
        {
            return;
        }

        // Delivery has committed. The recipient can still see it if the sender disconnects now.
        try
        {
            await RefreshAsync(session, recipient.CharacterId, session.Closing).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (session.Closing.IsCancellationRequested)
        {
            // The next login reads the letter from the inbox.
        }
    }

    private async ValueTask RefreshAsync(ClientSession session, uint characterId, CancellationToken cancellationToken)
    {
        if (!_subscriptions.TryGetValue(session, out var subscription))
        {
            return;
        }

        // Serialize snapshot reads and enqueues for this recipient, so that an old
        // snapshot never arrives after a newer one and replaces it.
        await subscription.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var selection = session.SelectedCharacterIds;
            if (session.IsClosing || !subscription.IsReady(selection))
            {
                return;
            }

            for (var slot = 0; slot < selection.Count; slot++)
            {
                if (selection[slot] == characterId)
                {
                    await SendMailboxAsync(session, selection, (byte)slot, cancellationToken).ConfigureAwait(false);
                    break;
                }
            }
        }
        finally
        {
            subscription.Gate.Release();
        }
    }

    private async ValueTask SendMailboxAsync(ClientSession session, IReadOnlyList<uint> selection, byte slot,
        CancellationToken cancellationToken)
    {
        var letters = await TryStoreAsync<IReadOnlyList<MailInfo>?>(
            async () => await store.ReadMailboxAsync(selection[slot], cancellationToken).ConfigureAwait(false),
            null, selection[slot], cancellationToken).ConfigureAwait(false);
        if (letters is not null)
        {
            session.SendForSelection(selection,
                new PcUpdateMail(slot, (uint)letters.Count, (uint)letters.Count(letter => letter.State == MailState.Unread), letters));
        }
    }

    private async ValueTask<T> TryStoreAsync<T>(Func<ValueTask<T>> operation, T failure, uint characterId,
        CancellationToken cancellationToken)
    {
        try
        {
            return await operation().ConfigureAwait(false);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            LogMailFailure(logger, exception, characterId);
            return failure;
        }
    }

    private uint Now() => checked((uint)time.GetUtcNow().ToUnixTimeSeconds());

    private static uint? CharacterAt(ClientSession session, byte slot)
    {
        var ids = session.SelectedCharacterIds;
        return slot < ids.Count ? ids[slot] : null;
    }

    private sealed class MailboxSubscription
    {
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public IReadOnlyList<uint>? LobbySelection { get; set; }
        public IReadOnlyList<uint>? AgentSelection { get; set; }

        public bool IsReady(IReadOnlyList<uint> selection) =>
            ReferenceEquals(LobbySelection, selection) && ReferenceEquals(AgentSelection, selection);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "A mail operation for character {CharacterId} could not be completed")]
    private static partial void LogMailFailure(ILogger logger, Exception exception, uint characterId);
}
