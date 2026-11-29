using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol;
using OpenTaan.Protocol.Friends;

namespace OpenTaan.GameServer.Friends;

/// <summary>Applies requests from a messenger connection already bound to the game session.</summary>
public sealed class FriendHandlers(IFriendStore store, FriendSystem friends) : IDisposable
{
    // Keep committed changes and their notifications in order with lobby and agent snapshots.
    private readonly SemaphoreSlim _operations = new(1, 1);

    internal ValueTask AddAsync(ClientSession primary, uint characterId, PqAddFriend request,
        Action<IPacket> reply, CancellationToken cancellationToken) =>
        ChangeAsync(primary, characterId, () => store.RequestAsync(characterId, request.FriendName, cancellationToken),
            change => friends.ReportRequest(primary, characterId, change, reply), cancellationToken);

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
            change => reply(new PrBlockFriend(change.Outcome == FriendOutcome.BlockChanged ? (byte)0 : (byte)1,
                request.CharacterId, request.Block)), cancellationToken);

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

    private async ValueTask ChangeAsync(ClientSession primary, uint characterId, Func<ValueTask<FriendChange>> commit,
        Action<FriendChange> report, CancellationToken cancellationToken)
    {
        await _operations.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (FriendSystem.OwnsPanel(primary, characterId))
            {
                report(await commit().ConfigureAwait(false));
            }
        }
        finally
        {
            _operations.Release();
        }
    }

    /// <inheritdoc/>
    public void Dispose() => _operations.Dispose();
}
