using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol.Friends;

namespace OpenTaan.GameServer.Friends;

internal enum FriendLocation
{
    Server,
    Lobby,
    Room,
    Game,
    Result,
}

/// <summary>The online characters and the friend lists currently shown by their clients.</summary>
public sealed class FriendSystem
{
    private readonly Lock _lock = new();
    private readonly Dictionary<uint, (ClientSession Session, FriendLocation Location)> _online = [];
    private readonly Dictionary<ClientSession, HashSet<uint>> _rosters = [];
    private readonly Dictionary<uint, HashSet<ClientSession>> _observers = [];

    /// <summary>Sends the first selected character's list as its client enters the lobby.</summary>
    internal void Sync(ClientSession session, IReadOnlyList<FriendRecord> records)
    {
        lock (_lock)
        {
            var friends = new FriendInfo[records.Count];
            ClearRosterLocked(session);

            for (var index = 0; index < records.Count; index++)
            {
                var record = records[index];
                var canWatch = record.Relationship is FriendRelationship.Confirmed or FriendRelationship.Blocked;
                friends[index] = DescribeLocked(record, canWatch);
                if (canWatch)
                {
                    WatchLocked(session, record.CharacterId);
                }
            }

            // Serialize the initial list and changes under one lock so a change cannot precede its row.
            session.Send(new PcFriendFirst());
            session.Send(new PcFriendList(friends));
            foreach (var friend in friends)
            {
                if (friend.IsOnline)
                {
                    session.Send(new PcFriendState(friend.CharacterId, true, friend.Location));
                }
            }
        }
    }

    internal void Move(ClientSession session, FriendLocation location)
    {
        lock (_lock)
        {
            foreach (var characterId in session.SelectedCharacterIds)
            {
                if (_online.TryGetValue(characterId, out var previous) && previous == (session, location))
                {
                    continue;
                }

                _online[characterId] = (session, location);
                TellLocked(characterId, location);
            }
        }
    }

    internal void Leave(ClientSession session, IReadOnlyList<uint> characterIds)
    {
        lock (_lock)
        {
            ClearRosterLocked(session);
            foreach (var characterId in characterIds)
            {
                if (_online.TryGetValue(characterId, out var presence) && presence.Session == session)
                {
                    _online.Remove(characterId);
                    TellLocked(characterId, null);
                }
            }
        }
    }

    private FriendInfo DescribeLocked(FriendRecord record, bool showPresence)
    {
        var status = record.Relationship switch
        {
            FriendRelationship.Confirmed => FriendStatus.Normal,
            FriendRelationship.PendingOutgoing => FriendStatus.PendingOutgoing,
            FriendRelationship.PendingIncoming => FriendStatus.PendingIncoming,
            FriendRelationship.Blocked => FriendStatus.Blocked,
            _ => throw new ArgumentOutOfRangeException(nameof(record)),
        };
        var location = showPresence && _online.TryGetValue(record.CharacterId, out var presence)
            ? presence.Location.ToString()
            : string.Empty;
        return new FriendInfo(record.RecordId, record.CharacterId, record.Name, string.Empty, location.Length != 0,
            status, record.RecordId, location, status == FriendStatus.Blocked, record.Level);
    }

    private void WatchLocked(ClientSession session, uint characterId)
    {
        if (!_rosters.TryGetValue(session, out var watched))
        {
            watched = [];
            _rosters.Add(session, watched);
        }

        watched.Add(characterId);
        if (!_observers.TryGetValue(characterId, out var observers))
        {
            observers = [];
            _observers.Add(characterId, observers);
        }

        observers.Add(session);
    }

    private void ClearRosterLocked(ClientSession session)
    {
        if (!_rosters.Remove(session, out var watched))
        {
            return;
        }

        foreach (var characterId in watched)
        {
            ForgetObserverLocked(session, characterId);
        }
    }

    private void ForgetObserverLocked(ClientSession session, uint characterId)
    {
        var observers = _observers[characterId];
        observers.Remove(session);
        if (observers.Count == 0)
        {
            _observers.Remove(characterId);
        }
    }

    private void TellLocked(uint characterId, FriendLocation? location)
    {
        if (!_observers.TryGetValue(characterId, out var observers))
        {
            return;
        }

        var packet = new PcFriendState(characterId, location.HasValue, location?.ToString() ?? string.Empty);
        foreach (var observer in observers)
        {
            observer.Send(packet);
        }
    }
}
