using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol;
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
    private readonly Dictionary<uint, (ClientSession Session, FriendLocation Location, string Name)> _online = [];
    private readonly Dictionary<string, uint> _onlineByName = new(CharacterNames.Comparer);
    private readonly Dictionary<ClientSession, HashSet<uint>> _rosters = [];
    private readonly Dictionary<uint, HashSet<ClientSession>> _observers = [];
    private readonly Dictionary<uint, (ClientSession Primary, Func<IPacket, bool> Send)> _messengers = [];
    private readonly Dictionary<uint, (ClientSession Session, HashSet<uint> Friends)> _roomFriends = [];

    // The logins whose characters show as offline to their friends, until they log out or
    // select other characters.
    private readonly HashSet<ClientSession> _hidden = [];

    internal event Action<uint>? PresenceChanged;

    internal void RememberRoomFriends(ClientSession session, IReadOnlyDictionary<uint, HashSet<uint>> confirmed)
    {
        lock (_lock)
        {
            foreach (var (characterId, friends) in confirmed)
            {
                if (!session.IsClosing && session.SelectedCharacterIds.Contains(characterId))
                {
                    _roomFriends[characterId] = (session, friends);
                }
            }
        }
    }

    internal IReadOnlySet<(uint First, uint Second)> ConfirmedPairs(IReadOnlyList<uint> characters)
    {
        var pairs = new HashSet<(uint First, uint Second)>();
        lock (_lock)
        {
            for (var left = 0; left < characters.Count; left++)
            {
                var first = characters[left];
                if (!_roomFriends.TryGetValue(first, out var firstRoster))
                {
                    continue;
                }

                for (var right = left + 1; right < characters.Count; right++)
                {
                    var second = characters[right];
                    if (firstRoster.Friends.Contains(second) && _roomFriends.TryGetValue(second, out var secondRoster)
                        && secondRoster.Friends.Contains(first))
                    {
                        pairs.Add((Math.Min(first, second), Math.Max(first, second)));
                    }
                }
            }
        }

        return pairs;
    }

    internal (ClientSession Session, FriendLocation Location)? PresenceOf(uint characterId)
    {
        lock (_lock)
        {
            return _online.TryGetValue(characterId, out var presence) && !presence.Session.IsClosing
                ? (presence.Session, presence.Location) : null;
        }
    }

    internal (ClientSession Session, uint CharacterId)? FindOnline(string name)
    {
        lock (_lock)
        {
            return _onlineByName.TryGetValue(name, out var characterId) && _online.TryGetValue(characterId, out var presence)
                && !presence.Session.IsClosing ? (presence.Session, characterId) : null;
        }
    }

    // Return the canonical target name only when the whisper can be shown. A whisper
    // to either local character uses the same client, so its outgoing echo is enough.
    internal string? DeliverWhisper(ClientSession sender, uint senderId, string targetName, IPacket packet)
    {
        lock (_lock)
        {
            if (!OwnsPanel(sender, senderId) || !_onlineByName.TryGetValue(targetName, out var targetId)
                || !_online.TryGetValue(targetId, out var target) || target.Session.IsClosing)
            {
                return null;
            }

            var selected = target.Session.SelectedCharacterNames;
            if (!selected.Any(character => character.Id == targetId))
            {
                return null;
            }

            return target.Session == sender || TrySendToMessengerLocked(selected[0].Id, packet) || target.Session.TrySend(packet)
                ? target.Name : null;
        }
    }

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

            // The client shows its player as visible whenever its list starts over.
            if (_hidden.Contains(session))
            {
                session.Send(new PrMyStateChange(true));
            }
        }
    }

    /// <summary>
    /// Shows every character of <paramref name="primary"/>'s login as offline to its friends,
    /// or as it is again, and tells its client which. The answer goes on the game connection,
    /// so it arrives after any friend list sent before it.
    /// </summary>
    internal void ChangeState(ClientSession primary, uint characterId, bool hide)
    {
        lock (_lock)
        {
            if (!OwnsPanel(primary, characterId))
            {
                return;
            }

            if (hide ? _hidden.Add(primary) : _hidden.Remove(primary))
            {
                foreach (var (id, _) in primary.SelectedCharacterNames)
                {
                    if (_online.TryGetValue(id, out var presence) && presence.Session == primary)
                    {
                        TellLocked(id, hide ? null : presence.Location);
                    }
                }
            }

            primary.Send(new PrMyStateChange(hide));
        }
    }

    internal static bool OwnsPanel(ClientSession primary, uint characterId)
    {
        var selected = primary.SelectedCharacterIds;
        return !primary.IsClosing && primary.IsLoggedIn && selected.Count > 0 && selected[0] == characterId;
    }

    internal void Attach(ClientSession primary, uint characterId, Func<IPacket, bool> send, IReadOnlyList<FriendRecord> records)
    {
        lock (_lock)
        {
            if (!OwnsPanel(primary, characterId))
            {
                return;
            }

            _messengers[characterId] = (primary, send);
            foreach (var record in records.Where(record => record.Relationship == FriendRelationship.PendingIncoming))
            {
                if (!send(new PqAdmitAddFriend(record.CharacterId, record.Name)))
                {
                    break;
                }
            }
        }
    }

    internal void Detach(ClientSession primary, uint characterId, Func<IPacket, bool> send)
    {
        lock (_lock)
        {
            if (_messengers.TryGetValue(characterId, out var messenger) && messenger == (primary, send))
            {
                _messengers.Remove(characterId);
            }
        }
    }

    internal void ReportRequest(ClientSession primary, uint characterId, FriendChange change, Action<IPacket> reply)
    {
        lock (_lock)
        {
            if (change.Outcome == FriendOutcome.Confirmed)
            {
                ConfirmLocked(primary, characterId, change.Owner!, change.Other!, reply);
                return;
            }

            if (change.Outcome == FriendOutcome.Requested && change is { Owner: { } owner, Other: { } other })
            {
                SendLocked(owner.CharacterId, new PqAdmitAddFriend(other.CharacterId, other.Name), allowGame: false);
            }

            var result = change.Outcome switch
            {
                FriendOutcome.Requested or FriendOutcome.AlreadyPending => AddFriendResult.Pending,
                FriendOutcome.NotFound => AddFriendResult.NoSuchCharacter,
                FriendOutcome.AlreadyFriends => AddFriendResult.AlreadyFriends,
                FriendOutcome.Self => AddFriendResult.SelfAdd,
                FriendOutcome.Full => AddFriendResult.ListFull,
                _ => AddFriendResult.Failed,
            };
            reply(new PrAddFriend(result, DescribeLocked(change.Owner)));
        }
    }

    internal void ReportAdmission(ClientSession primary, uint characterId, FriendChange change, Action<IPacket> reply)
    {
        lock (_lock)
        {
            switch (change.Outcome)
            {
                case FriendOutcome.Confirmed:
                    ConfirmLocked(primary, characterId, change.Owner!, change.Other!, reply);
                    break;

                case FriendOutcome.AlreadyConfirmed:
                    reply(new PrAddFriend(AddFriendResult.Success, DescribeLocked(change.Owner)));
                    break;

                case FriendOutcome.Full:
                    reply(new PrAddFriend(AddFriendResult.ListFull, DescribeLocked(change.Owner)));
                    break;

                case FriendOutcome.Rejected:
                    SendLocked(change.Owner!.CharacterId, new PrAddFriend(AddFriendResult.Failed, DescribeLocked(change.Other)));
                    break;
            }
        }
    }

    internal void ReportDeletion(ClientSession primary, uint characterId, PqDelFriend request, FriendChange change, Action<IPacket> reply)
    {
        lock (_lock)
        {
            if (change.Outcome != FriendOutcome.Deleted)
            {
                reply(new PrDelFriend(1, request.CharacterId, request.FriendRecordId));
                return;
            }

            SetConfirmedLocked(characterId, request.CharacterId, confirmed: false);
            SetConfirmedLocked(request.CharacterId, characterId, confirmed: false);
            if (change.Other is { } other)
            {
                if (PrimaryOfLocked(request.CharacterId) is { } peer)
                {
                    UnwatchLocked(peer, characterId);
                }

                SendLocked(request.CharacterId, new PrDelFriend(0, characterId, other.RecordId));
            }

            if (OwnsPanel(primary, characterId))
            {
                UnwatchLocked(primary, request.CharacterId);
            }

            reply(new PrDelFriend(0, request.CharacterId, request.FriendRecordId));
        }
    }

    internal void ReportBlock(uint characterId, PqBlockFriend request, FriendChange change, Action<IPacket> reply)
    {
        lock (_lock)
        {
            var changed = change.Outcome == FriendOutcome.BlockChanged;
            if (changed)
            {
                SetConfirmedLocked(characterId, request.CharacterId, confirmed: !request.Block);
            }

            reply(new PrBlockFriend(changed ? (byte)0 : (byte)1, request.CharacterId, request.Block));
        }
    }

    internal void Move(ClientSession session, FriendLocation location)
    {
        var changed = new List<uint>();
        lock (_lock)
        {
            foreach (var (characterId, name) in session.SelectedCharacterNames)
            {
                if (_online.TryGetValue(characterId, out var previous) && previous == (session, location, name))
                {
                    continue;
                }

                _online[characterId] = (session, location, name);
                _onlineByName[name] = characterId;
                if (!_hidden.Contains(session))
                {
                    TellLocked(characterId, location);
                }

                changed.Add(characterId);
            }
        }

        foreach (var characterId in changed)
        {
            PresenceChanged?.Invoke(characterId);
        }
    }

    // A character online on session is known by its new name from now on, and no longer
    // by the one it had. Friends' lists show the name they were sent until they are sent again.
    internal void Rename(ClientSession session, uint characterId, string name)
    {
        lock (_lock)
        {
            if (!_online.TryGetValue(characterId, out var presence) || presence.Session != session)
            {
                return;
            }

            if (_onlineByName.TryGetValue(presence.Name, out var namedCharacterId) && namedCharacterId == characterId)
            {
                _onlineByName.Remove(presence.Name);
            }

            _online[characterId] = presence with { Name = name };
            _onlineByName[name] = characterId;
        }
    }

    internal void Leave(ClientSession session, IReadOnlyList<uint> characterIds)
    {
        var changed = new List<uint>();
        lock (_lock)
        {
            ClearRosterLocked(session);
            var hidden = _hidden.Remove(session);
            foreach (var characterId in characterIds)
            {
                if (_roomFriends.TryGetValue(characterId, out var roster) && roster.Session == session)
                {
                    _roomFriends.Remove(characterId);
                }

                if (_messengers.TryGetValue(characterId, out var messenger) && messenger.Primary == session)
                {
                    _messengers.Remove(characterId);
                }

                if (_online.TryGetValue(characterId, out var presence) && presence.Session == session)
                {
                    _online.Remove(characterId);
                    if (_onlineByName.TryGetValue(presence.Name, out var namedCharacterId) && namedCharacterId == characterId)
                    {
                        _onlineByName.Remove(presence.Name);
                    }

                    // Friends of a hidden character already see it offline.
                    if (!hidden)
                    {
                        TellLocked(characterId, null);
                    }

                    changed.Add(characterId);
                }
            }
        }

        foreach (var characterId in changed)
        {
            PresenceChanged?.Invoke(characterId);
        }
    }

    private void ConfirmLocked(ClientSession primary, uint characterId, FriendRecord mine, FriendRecord theirs, Action<IPacket> reply)
    {
        SetConfirmedLocked(characterId, mine.CharacterId, confirmed: true);
        SetConfirmedLocked(mine.CharacterId, characterId, confirmed: true);
        var peerInfo = DescribeLocked(theirs);
        SendLocked(mine.CharacterId, new PrAddFriend(AddFriendResult.Success, peerInfo));
        if (peerInfo.IsOnline)
        {
            SendLocked(mine.CharacterId, new PcFriendState(characterId, true, peerInfo.Location));
        }

        if (PrimaryOfLocked(mine.CharacterId) is { } peer)
        {
            WatchLocked(peer, characterId);
        }

        var ownerInfo = DescribeLocked(mine);
        reply(new PrAddFriend(AddFriendResult.Success, ownerInfo));
        if (ownerInfo.IsOnline)
        {
            reply(new PcFriendState(mine.CharacterId, true, ownerInfo.Location));
        }

        if (OwnsPanel(primary, characterId))
        {
            WatchLocked(primary, mine.CharacterId);
        }
    }

    private void SetConfirmedLocked(uint characterId, uint friendId, bool confirmed)
    {
        if (_roomFriends.TryGetValue(characterId, out var roster))
        {
            if (confirmed)
            {
                roster.Friends.Add(friendId);
            }
            else
            {
                roster.Friends.Remove(friendId);
            }
        }
    }

    private FriendInfo DescribeLocked(FriendRecord? record, bool showPresence = true)
    {
        if (record is null)
        {
            return FriendInfo.Empty;
        }

        var status = record.Relationship switch
        {
            FriendRelationship.Confirmed => FriendStatus.Normal,
            FriendRelationship.PendingOutgoing or FriendRelationship.PendingIncoming => FriendStatus.Pending,
            FriendRelationship.Blocked => FriendStatus.Blocked,
            _ => throw new ArgumentOutOfRangeException(nameof(record)),
        };
        var location = showPresence && _online.TryGetValue(record.CharacterId, out var presence) && !_hidden.Contains(presence.Session)
            ? presence.Location.ToString()
            : string.Empty;
        return new FriendInfo(record.RecordId, record.CharacterId, record.Name, string.Empty, location.Length != 0,
            status, record.RecordId, location, status == FriendStatus.Blocked, record.Level);
    }

    private ClientSession? PrimaryOfLocked(uint characterId) =>
        _online.TryGetValue(characterId, out var presence) && OwnsPanel(presence.Session, characterId) ? presence.Session : null;

    private void SendLocked(uint characterId, IPacket packet, bool allowGame = true)
    {
        if (!TrySendToMessengerLocked(characterId, packet) && allowGame)
        {
            PrimaryOfLocked(characterId)?.Send(packet);
        }
    }

    private bool TrySendToMessengerLocked(uint characterId, IPacket packet) =>
        _messengers.TryGetValue(characterId, out var messenger) && OwnsPanel(messenger.Primary, characterId) && messenger.Send(packet);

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

    private void UnwatchLocked(ClientSession session, uint characterId)
    {
        if (_rosters.TryGetValue(session, out var watched) && watched.Remove(characterId))
        {
            ForgetObserverLocked(session, characterId);
        }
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
