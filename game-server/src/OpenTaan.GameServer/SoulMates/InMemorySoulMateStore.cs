using OpenTaan.GameServer.Characters;

namespace OpenTaan.GameServer.SoulMates;

/// <summary>Soul mate state held with an in-memory character catalog.</summary>
public sealed class InMemorySoulMateStore : ISoulMateStore
{
    private readonly InMemoryCharacterStore _characters;
    private readonly Dictionary<(uint First, uint Second), DateTimeOffset> _relationships = [];
    private readonly Dictionary<(uint Requester, uint Target), DateTimeOffset> _invitations = [];
    private readonly Dictionary<(uint CharacterId, byte Slot), SoulMateBonus> _bonuses = [];
    private readonly TimeProvider _time;

    public InMemorySoulMateStore(InMemoryCharacterStore characters, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(characters);
        _characters = characters;
        _time = time ?? TimeProvider.System;
        _characters.AttachSoulMateGuard(HasRelationship);
    }

    public ValueTask<IReadOnlyList<SoulMateRecord>> ListAsync(uint characterId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_characters.SyncRoot)
        {
            RemoveDeleted();
            IReadOnlyList<SoulMateRecord> records = _relationships
                .Where(entry => entry.Key.First == characterId || entry.Key.Second == characterId)
                .Select(entry => (Mate: entry.Key.First == characterId ? entry.Key.Second : entry.Key.First, Started: entry.Value))
                .OrderBy(entry => entry.Started).ThenBy(entry => entry.Mate)
                .Select(entry => Describe(_characters.FindById(entry.Mate)!, entry.Started))
                .ToArray();
            return ValueTask.FromResult(records);
        }
    }

    public ValueTask<SoulMateChange> InviteAsync(
        uint requesterId, string targetName, Func<uint, bool> isOnline, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(targetName);
        ArgumentNullException.ThrowIfNull(isOnline);
        cancellationToken.ThrowIfCancellationRequested();
        var name = targetName.Trim();
        lock (_characters.SyncRoot)
        {
            var requester = _characters.FindById(requesterId);
            if (requester is null)
            {
                return ValueTask.FromResult(new SoulMateChange(SoulMateOutcome.Invalid));
            }

            var target = CharacterNames.IsValid(name) ? _characters.FindByName(name) : null;
            if (target is null)
            {
                return ValueTask.FromResult(new SoulMateChange(SoulMateOutcome.Missing, Peer(requester)));
            }

            RemoveDeleted();
            var now = _time.GetUtcNow();
            var result = Pair(requester, target).Invite(now, isOnline);
            if (result.Outcome == SoulMateOutcome.Invited)
            {
                _invitations[(requesterId, target.CharacterId)] = now + SoulMatePair.InvitationLifetime;
            }

            return ValueTask.FromResult(result);
        }
    }

    public ValueTask<SoulMateChange> AnswerAsync(
        uint targetId, uint requesterId, bool accept, Func<uint, bool> isOnline, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(isOnline);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_characters.SyncRoot)
        {
            if (_characters.FindById(requesterId) is not { } requester || _characters.FindById(targetId) is not { } target)
            {
                return ValueTask.FromResult(new SoulMateChange(SoulMateOutcome.Missing));
            }

            RemoveDeleted();
            var now = _time.GetUtcNow();
            var result = Pair(requester, target).Answer(now, accept, isOnline);
            _invitations.Remove((requesterId, targetId));
            if (result.Outcome == SoulMateOutcome.Accepted)
            {
                _invitations.Remove((targetId, requesterId));
                _relationships.Add(SoulMatePair.Key(requesterId, targetId), now);
            }

            return ValueTask.FromResult(result);
        }
    }

    public ValueTask<SoulMateChange> DeleteAsync(uint characterId, uint mateId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_characters.SyncRoot)
        {
            if (_characters.FindById(characterId) is not { } character || _characters.FindById(mateId) is not { } mate)
            {
                return ValueTask.FromResult(new SoulMateChange(SoulMateOutcome.Missing));
            }

            var deleted = _relationships.Remove(SoulMatePair.Key(characterId, mateId));
            return ValueTask.FromResult(new SoulMateChange(deleted ? SoulMateOutcome.Deleted : SoulMateOutcome.Missing,
                Peer(character), Peer(mate)));
        }
    }

    public ValueTask<SoulMateBonus> BonusAsync(uint characterId, byte slot, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_characters.SyncRoot)
        {
            return ValueTask.FromResult(_characters.FindById(characterId) is not null
                ? _bonuses.GetValueOrDefault((characterId, slot)) : default);
        }
    }

    public ValueTask<bool> SetBonusAsync(uint characterId, byte slot, SoulMateBonus bonus, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_characters.SyncRoot)
        {
            if (slot > 1 || _characters.FindById(characterId) is null)
            {
                return ValueTask.FromResult(false);
            }

            _bonuses[(characterId, slot)] = bonus;
            return ValueTask.FromResult(true);
        }
    }

    private SoulMatePair Pair(Character requester, Character target) => new(
        Peer(requester), Peer(target), _relationships.ContainsKey(SoulMatePair.Key(requester.CharacterId, target.CharacterId)),
        Count(requester.CharacterId), Count(target.CharacterId),
        _invitations.TryGetValue((requester.CharacterId, target.CharacterId), out var expires) ? expires : null);

    private int Count(uint id) => _relationships.Keys.Count(pair => pair.First == id || pair.Second == id);

    // The character store calls this under SyncRoot as part of its deletion check.
    private bool HasRelationship(uint id) => _relationships.Keys.Any(pair => pair.First == id || pair.Second == id);

    private void RemoveDeleted()
    {
        foreach (var pair in _relationships.Keys)
        {
            if (_characters.FindById(pair.First) is null || _characters.FindById(pair.Second) is null)
            {
                _relationships.Remove(pair);
            }
        }

        var now = _time.GetUtcNow();
        foreach (var entry in _invitations)
        {
            if (entry.Value <= now || _characters.FindById(entry.Key.Requester) is null || _characters.FindById(entry.Key.Target) is null)
            {
                _invitations.Remove(entry.Key);
            }
        }

        foreach (var key in _bonuses.Keys)
        {
            if (_characters.FindById(key.CharacterId) is null)
            {
                _bonuses.Remove(key);
            }
        }
    }

    private static SoulMatePeer Peer(Character character) => new(character.CharacterId, character.Name);

    private static SoulMateRecord Describe(Character character, DateTimeOffset started) =>
        new(character.CharacterId, character.Name, character.Info.Level, character.Appearance, started, 0, 0, string.Empty);
}
