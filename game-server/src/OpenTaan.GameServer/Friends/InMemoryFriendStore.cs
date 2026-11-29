using OpenTaan.GameServer.Characters;

namespace OpenTaan.GameServer.Friends;

/// <summary>Friend rows that live for the lifetime of the in-memory character store.</summary>
public sealed class InMemoryFriendStore(InMemoryCharacterStore characters) : IFriendStore
{
    private readonly Dictionary<(uint OwnerId, uint FriendId), (uint RecordId, FriendRelationship Relationship)> _records = [];
    private long _nextId = 1;

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<FriendRecord>> ListAsync(uint ownerCharacterId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (characters.SyncRoot)
        {
            RemoveDeleted();
            IReadOnlyList<FriendRecord> records = _records
                .Where(entry => entry.Key.OwnerId == ownerCharacterId)
                .OrderBy(entry => entry.Value.RecordId)
                .Select(entry => FriendCharacter.From(characters.FindById(entry.Key.FriendId)!)
                    .Row(entry.Value.RecordId, entry.Value.Relationship))
                .ToArray();
            return ValueTask.FromResult(records);
        }
    }

    /// <inheritdoc/>
    public ValueTask<FriendChange> RequestAsync(uint ownerCharacterId, string targetName, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(targetName);
        cancellationToken.ThrowIfCancellationRequested();
        var name = targetName.Trim();
        if (!CharacterNames.IsValid(name))
        {
            return ValueTask.FromResult(new FriendChange(FriendOutcome.NotFound));
        }

        lock (characters.SyncRoot)
        {
            return ValueTask.FromResult(characters.FindByName(name) is { } other
                ? Change(ownerCharacterId, other, FriendOutcome.NotFound, static pair => pair.Request())
                : new FriendChange(FriendOutcome.NotFound));
        }
    }

    /// <inheritdoc/>
    public ValueTask<FriendChange> AdmitAsync(
        uint ownerCharacterId, uint requesterCharacterId, string requesterName, bool accept, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(requesterName);
        return ChangeById(ownerCharacterId, requesterCharacterId, pair => pair.Admit(requesterName.Trim(), accept), cancellationToken);
    }

    /// <inheritdoc/>
    public ValueTask<FriendChange> DeleteAsync(
        uint ownerCharacterId, uint targetCharacterId, uint recordId, CancellationToken cancellationToken) =>
        ChangeById(ownerCharacterId, targetCharacterId, pair => pair.Delete(recordId), cancellationToken);

    /// <inheritdoc/>
    public ValueTask<FriendChange> SetBlockedAsync(
        uint ownerCharacterId, uint targetCharacterId, uint recordId, bool blocked, CancellationToken cancellationToken) =>
        ChangeById(ownerCharacterId, targetCharacterId, pair => pair.SetBlocked(recordId, blocked), cancellationToken);

    private ValueTask<FriendChange> ChangeById(
        uint ownerId, uint otherId, Func<FriendPair, FriendChange> decide, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (characters.SyncRoot)
        {
            return ValueTask.FromResult(characters.FindById(otherId) is { } other
                ? Change(ownerId, other, FriendOutcome.Invalid, decide)
                : new FriendChange(FriendOutcome.Invalid));
        }
    }

    private FriendChange Change(uint ownerId, Character other, FriendOutcome missingOwner, Func<FriendPair, FriendChange> decide)
    {
        if (characters.FindById(ownerId) is not { } ownerCharacter)
        {
            return new FriendChange(missingOwner);
        }

        RemoveDeleted();
        var owner = FriendCharacter.From(ownerCharacter);
        var target = FriendCharacter.From(other);
        var pair = new FriendPair(owner, target, Find(owner.Id, target), Find(target.Id, owner), Count(owner.Id), Count(target.Id));
        var change = decide(pair);

        switch (change.Outcome)
        {
            case FriendOutcome.Requested:
                var ownerRecord = change.Owner! with { RecordId = checked((uint)_nextId) };
                var otherRecord = change.Other! with { RecordId = checked((uint)(_nextId + 1)) };
                _nextId += 2;
                Keep(owner.Id, ownerRecord);
                Keep(target.Id, otherRecord);
                return change with { Owner = ownerRecord, Other = otherRecord };

            case FriendOutcome.Confirmed:
                Keep(owner.Id, change.Owner!);
                Keep(target.Id, change.Other!);
                break;

            case FriendOutcome.Rejected or FriendOutcome.Deleted:
                _records.Remove((owner.Id, target.Id));
                _records.Remove((target.Id, owner.Id));
                break;

            case FriendOutcome.BlockChanged:
                Keep(owner.Id, change.Owner!);
                break;
        }

        return change;
    }

    private FriendRecord? Find(uint ownerId, FriendCharacter friend) =>
        _records.TryGetValue((ownerId, friend.Id), out var row) ? friend.Row(row.RecordId, row.Relationship) : null;

    private int Count(uint ownerId) => _records.Keys.Count(pair => pair.OwnerId == ownerId);

    private void Keep(uint ownerId, FriendRecord record) =>
        _records[(ownerId, record.CharacterId)] = (record.RecordId, record.Relationship);

    private void RemoveDeleted()
    {
        // PostgreSQL cascades these rows when the character is deleted. In memory the same
        // result is observable under the character lock before a list or an operation.
        foreach (var key in _records.Keys)
        {
            if (characters.FindById(key.OwnerId) is null || characters.FindById(key.FriendId) is null)
            {
                _records.Remove(key);
            }
        }
    }
}
