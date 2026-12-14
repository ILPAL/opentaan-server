using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol;
using OpenTaan.Protocol.Friends;

namespace OpenTaan.GameServer.Friends;

/// <summary>Applies requests from a messenger connection already bound to the game session.</summary>
public sealed partial class FriendHandlers(IFriendStore store, FriendSystem friends, ILogger<FriendHandlers> logger) : IDisposable
{
    // Keep committed changes and their notifications in order with lobby and agent snapshots.
    private readonly SemaphoreSlim _operations = new(1, 1);

    // The client sends no other friend request until this one is answered, and only an
    // answer or a restart ends that wait: so every request is answered, as failed if need be.
    internal ValueTask AddAsync(ClientSession primary, uint characterId, PqAddFriend request,
        Action<IPacket> reply, CancellationToken cancellationToken) =>
        ChangeAsync(primary, characterId, () => store.RequestAsync(characterId, request.FriendName, cancellationToken),
            change => friends.ReportRequest(primary, characterId, change, reply), cancellationToken,
            failed: () => reply(new PrAddFriend(AddFriendResult.Failed, FriendInfo.Empty)));

    internal ValueTask AdmitAsync(ClientSession primary, uint characterId, PrAdmitAddFriend request,
        Action<IPacket> reply, CancellationToken cancellationToken) =>
        ChangeAsync(primary, characterId,
            () => store.AdmitAsync(characterId, request.CharacterId, request.CharacterName, request.Accept, cancellationToken),
            change => friends.ReportAdmission(primary, characterId, change, reply), cancellationToken);

    internal ValueTask DeleteAsync(ClientSession primary, uint characterId, PqDelFriend request,
        Action<IPacket> reply, CancellationToken cancellationToken) =>
        ChangeAsync(primary, characterId,
            () => store.DeleteAsync(characterId, request.CharacterId, request.FriendRecordId, cancellationToken),
            change => friends.ReportDeletion(primary, characterId, request, change, reply), cancellationToken);

    internal ValueTask BlockAsync(ClientSession primary, uint characterId, PqBlockFriend request,
        Action<IPacket> reply, CancellationToken cancellationToken) =>
        ChangeAsync(primary, characterId,
            () => store.SetBlockedAsync(characterId, request.CharacterId, request.FriendRecordId, request.Block, cancellationToken),
            change => friends.ReportBlock(characterId, request, change, reply), cancellationToken);

    // Kept in memory only, so it waits on no store operation.
    internal ValueTask ChangeStateAsync(ClientSession primary, uint characterId, PqMyStateChange request)
    {
        friends.ChangeState(primary, characterId, request.Hide);
        return ValueTask.CompletedTask;
    }

    internal ValueTask AttachAsync(ClientSession primary, uint characterId, Func<IPacket, bool> send,
        CancellationToken cancellationToken) =>
        WithRosterAsync(characterId, records => friends.Attach(primary, characterId, send, records), cancellationToken);

    internal void Detach(ClientSession primary, uint characterId, Func<IPacket, bool> send) =>
        friends.Detach(primary, characterId, send);

    internal async ValueTask WithRosterAsync(uint characterId, Action<IReadOnlyList<FriendRecord>> apply,
        CancellationToken cancellationToken)
    {
        await _operations.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var records = await store.ListAsync(characterId, cancellationToken).ConfigureAwait(false);
            apply(records);
        }
        finally
        {
            _operations.Release();
        }
    }

    // Load every selected character's friendships before seating. Match results can then
    // use the same committed changes as the friend panel without waiting on storage.
    internal async ValueTask LoadRoomFriendsAsync(ClientSession session, CancellationToken cancellationToken)
    {
        await _operations.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var confirmed = new Dictionary<uint, HashSet<uint>>();
            foreach (var characterId in session.SelectedCharacterIds)
            {
                var records = await store.ListAsync(characterId, cancellationToken).ConfigureAwait(false);
                confirmed.Add(characterId, records.Where(record => record.Relationship == FriendRelationship.Confirmed)
                    .Select(record => record.CharacterId).ToHashSet());
            }

            friends.RememberRoomFriends(session, confirmed);
        }
        finally
        {
            _operations.Release();
        }
    }

    // Given a failure answer, a request that cannot be carried out gets it. Without one, it
    // goes unanswered when the connection shows another list, and a failing store closes the
    // messenger; the client waits on no answer to these, and opens its messenger again.
    private async ValueTask ChangeAsync(ClientSession primary, uint characterId, Func<ValueTask<FriendChange>> commit,
        Action<FriendChange> report, CancellationToken cancellationToken, Action? failed = null)
    {
        await _operations.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!FriendSystem.OwnsPanel(primary, characterId))
            {
                failed?.Invoke();
                return;
            }

            FriendChange change;
            try
            {
                change = await commit().ConfigureAwait(false);
            }
            catch (Exception exception) when (failed is not null && !cancellationToken.IsCancellationRequested)
            {
                LogFailed(logger, exception, primary.Id);
                failed();
                return;
            }

            report(change);
        }
        finally
        {
            _operations.Release();
        }
    }

    /// <inheritdoc/>
    public void Dispose() => _operations.Dispose();

    [LoggerMessage(Level = LogLevel.Error, Message = "Connection {ConnectionId}'s friend request could not be kept; it was answered as failed")]
    private static partial void LogFailed(ILogger logger, Exception exception, long connectionId);
}
