using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Friends;
using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol;
using OpenTaan.Protocol.SoulMates;

namespace OpenTaan.GameServer.SoulMates;

/// <summary>Publishes committed soulmate relationships and updates to the clients showing them.</summary>
public sealed class SoulMateSystem : IDisposable
{
    private readonly ISoulMateStore _store;
    private readonly FriendSystem _presence;
    private readonly ClientClock _clock;
    private readonly SemaphoreSlim _operations = new(1, 1);
    private readonly Lock _lock = new();
    private readonly Dictionary<ClientSession, Panel> _panels = [];
    private readonly Dictionary<uint, Dictionary<ClientSession, SoulMateRecord>> _viewers = [];

    public SoulMateSystem(ISoulMateStore store, FriendSystem presence, ClientClock clock)
    {
        _store = store;
        _presence = presence;
        _clock = clock;
        _presence.PresenceChanged += PresenceChanged;
    }

    internal ValueTask SyncAsync(ClientSession session, Character character, CancellationToken cancellationToken) =>
        ApplyAsync(session, character.CharacterId, async () =>
        {
            lock (_lock)
            {
                if (_panels.TryGetValue(session, out var panel) && panel.Hydrated)
                {
                    return;
                }
            }

            var records = await _store.ListAsync(character.CharacterId, cancellationToken).ConfigureAwait(false);
            var mainBonus = await _store.BonusAsync(character.CharacterId, 0, cancellationToken).ConfigureAwait(false);
            var otherBonus = await _store.BonusAsync(character.CharacterId, 1, cancellationToken).ConfigureAwait(false);

            lock (_lock)
            {
                if (session.IsClosing)
                {
                    return;
                }

                var panel = PanelLocked(session);
                var unseen = records.Where(record => !panel.Mates.Contains(record.CharacterId)).ToArray();
                if (unseen.Length > 0)
                {
                    session.Send(Materialize(unseen));
                    foreach (var record in unseen)
                    {
                        TrackLocked(session, record);
                    }
                }

                panel.Hydrated = true;
                if (character.Info.SoulPoints != 0)
                {
                    session.Send(new PcSoulMateUpdateSoulPoint(character.CharacterId, character.Info.SoulPoints));
                }

                SendBonusIfSet(session, 0, mainBonus);
                SendBonusIfSet(session, 1, otherBonus);
            }
        }, cancellationToken);

    internal ValueTask InviteAsync(ClientSession session, uint characterId, PqSoulMateAddSoulMate request,
        Action<IPacket> reply, CancellationToken cancellationToken) =>
        ApplyAsync(session, characterId, async () =>
        {
            var name = request.TargetName.Trim();
            var change = await _store.InviteAsync(characterId, name, HasPanel, cancellationToken).ConfigureAwait(false);
            if (change.Outcome == SoulMateOutcome.Invited)
            {
                var actor = change.Requester!;
                SessionOf(change.Target!.CharacterId)?.Send(new PcSoulMateRequestedAddSoulMate(actor.CharacterId, actor.Name));
            }

            var code = change.Outcome switch
            {
                SoulMateOutcome.Invited or SoulMateOutcome.AlreadyInvited => 0,
                SoulMateOutcome.Missing or SoulMateOutcome.Offline => 1,
                SoulMateOutcome.AlreadyMates => 2,
                SoulMateOutcome.Invalid when change.Target?.CharacterId == characterId => 2,
                SoulMateOutcome.RequesterFull => 3,
                SoulMateOutcome.TargetFull => 4,
                _ => 11,
            };
            reply(new PrSoulMateAddSoulMate((byte)code, change.Target?.Name ?? name));
        }, cancellationToken);

    internal ValueTask AnswerAsync(ClientSession session, uint characterId, PrSoulMateRequestedAddSoulMate answer,
        Action<IPacket> reply, CancellationToken cancellationToken) =>
        ApplyAsync(session, characterId, async () =>
        {
            var change = await _store.AnswerAsync(characterId, answer.RequesterId, answer.Accept, HasPanel, cancellationToken)
                .ConfigureAwait(false);
            if (change.Outcome == SoulMateOutcome.Missing || change is not { Requester: { } requester, Target: { } target })
            {
                return;
            }

            var other = SessionOf(requester.CharacterId);
            if (change.Outcome == SoulMateOutcome.Denied)
            {
                other?.Send(new PcSoulMateResultAddSoulMate(target.Name, 1));
                return;
            }

            if (change.Outcome == SoulMateOutcome.Accepted)
            {
                // Complete publication of the committed relationship if the accepting player disconnects.
                var own = await _store.ListAsync(characterId, CancellationToken.None).ConfigureAwait(false);
                var peers = await _store.ListAsync(requester.CharacterId, CancellationToken.None).ConfigureAwait(false);
                lock (_lock)
                {
                    if (other is not null && !other.IsClosing)
                    {
                        PublishAddedLocked(other, peers, target.CharacterId, other.Send);
                        other.Send(new PcSoulMateResultAddSoulMate(target.Name, 0));
                    }

                    if (!session.IsClosing)
                    {
                        PublishAddedLocked(session, own, requester.CharacterId, reply);
                        reply(new PcSoulMateResultAddSoulMate(requester.Name, 0));
                    }
                }

                return;
            }

            var code = change.Outcome switch
            {
                SoulMateOutcome.RequesterFull => 2,
                SoulMateOutcome.TargetFull => 3,
                SoulMateOutcome.AlreadyMates => 4,
                SoulMateOutcome.Offline => 5,
                _ => 11,
            };
            other?.Send(new PcSoulMateResultAddSoulMate(target.Name, (byte)code));
            reply(new PcSoulMateResultAddSoulMate(requester.Name, (byte)code));
        }, cancellationToken);

    internal ValueTask DeleteAsync(ClientSession session, uint characterId, PqSoulMateDelSoulMate request,
        Action<IPacket> reply, CancellationToken cancellationToken) =>
        ApplyAsync(session, characterId, async () =>
        {
            var mateId = request.TargetMateId;
            var change = await _store.DeleteAsync(characterId, mateId, cancellationToken).ConfigureAwait(false);
            var deleted = change.Outcome == SoulMateOutcome.Deleted;
            var response = new PcSoulMateDelSoulMate(characterId, mateId, deleted ? (byte)0 : (byte)1);
            lock (_lock)
            {
                if (deleted)
                {
                    UntrackLocked(session, mateId);
                    if (SessionOf(mateId) is { } other)
                    {
                        UntrackLocked(other, characterId);
                        other.Send(response);
                    }
                }

                reply(response);
            }
        }, cancellationToken);

    internal async ValueTask UpdateBonusAsync(ClientSession session, PcSoulMateUpdateBonusSetting packet,
        CancellationToken cancellationToken)
    {
        if (packet.Slot > 1)
        {
            return;
        }

        var characterId = session.SelectedCharacterIds.FirstOrDefault();
        if (characterId != 0)
        {
            await _store.SetBonusAsync(characterId, packet.Slot, new SoulMateBonus(packet.Exp, packet.Gold), cancellationToken)
                .ConfigureAwait(false);
        }

        // The client's target field is uninitialized. Echo the authenticated panel's slot.
        session.Send(PcSoulMateUpdateBonusSetting.ForSlot(packet.Slot, packet.Exp, packet.Gold));
    }

    internal void LevelChanged(uint characterId, ushort level)
    {
        lock (_lock)
        {
            if (!_viewers.TryGetValue(characterId, out var viewers))
            {
                return;
            }

            foreach (var (session, record) in viewers)
            {
                var updated = record with { Level = level };
                viewers[session] = updated;
                session.Send(new PcSoulMateUpdateMateInfo(Info(updated), string.Empty, 1));
            }
        }
    }

    internal void Leave(ClientSession session)
    {
        lock (_lock)
        {
            if (_panels.Remove(session, out var panel))
            {
                foreach (var mateId in panel.Mates)
                {
                    RemoveViewerLocked(session, mateId);
                }
            }
        }
    }

    private async ValueTask ApplyAsync(ClientSession session, uint characterId, Func<Task> operation, CancellationToken cancellationToken)
    {
        await _operations.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (FriendSystem.OwnsPanel(session, characterId))
            {
                await operation().ConfigureAwait(false);
            }
        }
        finally
        {
            _operations.Release();
        }
    }

    private bool HasPanel(uint characterId) => SessionOf(characterId) is not null;

    private ClientSession? SessionOf(uint characterId) =>
        _presence.PresenceOf(characterId) is { Session: var session } && FriendSystem.OwnsPanel(session, characterId) ? session : null;

    private PcSoulMateAddSoulMate Materialize(IReadOnlyList<SoulMateRecord> records)
    {
        var online = new List<uint>();
        var locations = new List<string>();
        foreach (var record in records)
        {
            if (_presence.PresenceOf(record.CharacterId) is { Location: var location })
            {
                online.Add(record.CharacterId);
                locations.Add(location.ToString());
            }
        }

        return new PcSoulMateAddSoulMate([.. records.Select(Info)], [.. records.Select(record => record.Appearance)], online, locations);
    }

    private SoulMateInfo Info(SoulMateRecord record) => new(record.CharacterId, record.Level, record.Name,
        _clock.At(record.StartedAt), record.TotalPoints, record.WeeklyPoints, record.PreviewStageType);

    private void PublishAddedLocked(ClientSession session, IReadOnlyList<SoulMateRecord> records, uint mateId, Action<IPacket> send)
    {
        if (records.FirstOrDefault(record => record.CharacterId == mateId) is { } record)
        {
            send(Materialize([record]));
            TrackLocked(session, record);
        }
    }

    private void PresenceChanged(uint characterId)
    {
        lock (_lock)
        {
            if (_viewers.TryGetValue(characterId, out var viewers))
            {
                var presence = _presence.PresenceOf(characterId);
                var packet = new PcSoulMateTellLogInOut(characterId, presence?.Location.ToString() ?? string.Empty,
                    string.Empty, presence is not null);
                foreach (var session in viewers.Keys)
                {
                    session.Send(packet);
                }
            }
        }
    }

    private Panel PanelLocked(ClientSession session)
    {
        if (!_panels.TryGetValue(session, out var panel))
        {
            panel = new Panel();
            _panels.Add(session, panel);
        }

        return panel;
    }

    private void TrackLocked(ClientSession session, SoulMateRecord record)
    {
        PanelLocked(session).Mates.Add(record.CharacterId);
        if (!_viewers.TryGetValue(record.CharacterId, out var viewers))
        {
            viewers = [];
            _viewers.Add(record.CharacterId, viewers);
        }

        viewers[session] = record;
    }

    private void UntrackLocked(ClientSession session, uint mateId)
    {
        if (_panels.TryGetValue(session, out var panel) && panel.Mates.Remove(mateId))
        {
            RemoveViewerLocked(session, mateId);
        }
    }

    private void RemoveViewerLocked(ClientSession session, uint mateId)
    {
        var viewers = _viewers[mateId];
        viewers.Remove(session);
        if (viewers.Count == 0)
        {
            _viewers.Remove(mateId);
        }
    }

    private static void SendBonusIfSet(ClientSession session, byte slot, SoulMateBonus bonus)
    {
        if (bonus.Experience || bonus.Gold)
        {
            session.Send(PcSoulMateUpdateBonusSetting.ForSlot(slot, bonus.Experience, bonus.Gold));
        }
    }

    private sealed class Panel
    {
        public HashSet<uint> Mates { get; } = [];
        public bool Hydrated { get; set; }
    }

    public void Dispose()
    {
        _presence.PresenceChanged -= PresenceChanged;
        _operations.Dispose();
    }
}
