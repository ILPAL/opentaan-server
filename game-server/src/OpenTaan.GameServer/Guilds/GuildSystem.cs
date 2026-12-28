using Microsoft.Extensions.Options;
using OpenTaan.GameServer.Friends;
using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol;
using OpenTaan.Protocol.Chat;
using OpenTaan.Protocol.Friends;
using OpenTaan.Protocol.Guilds;

namespace OpenTaan.GameServer.Guilds;

/// <summary>Shows each player its first character's guild, and keeps every member shown it up to date.</summary>
/// <remarks>
/// <para>
/// A client is sent its guild the first time it enters a lobby, and from then on only what
/// changes. One whose character is in no guild is told to forget any it has: it keeps the
/// guild of a character played before, on another login, until it is told.
/// </para>
/// <para>
/// The client fails when it is told who is online, or a member's level, while it has no
/// guild. So all a player is told of its guild goes over its game connection, where
/// nothing overtakes what was sent before it, and only to those shown one.
/// </para>
/// <para>
/// A player hidden from its friends is not hidden from its guild.
/// </para>
/// <para>
/// The client shows a dialog on any screen, a match's included, where it would take the
/// turn's time. So during a match and on its result screen a player is sent none but the
/// answers to what it asked itself: it is asked about an invitation after the match, and
/// sees what else happened in its guild's panel.
/// </para>
/// <para>
/// Changes to guilds are made and told one at a time. The lock here may be taken under the
/// rooms' lock, and takes only the friends' lock under it.
/// </para>
/// </remarks>
public sealed class GuildSystem : IDisposable
{
    private readonly IGuildStore _store;
    private readonly FriendSystem _presence;
    private readonly GuildOptions _options;
    private readonly SemaphoreSlim _operations = new(1, 1);
    private readonly Lock _lock = new();

    // Every connection told of its guild, or that it has none.
    private readonly HashSet<ClientSession> _told = [];

    // The guilds some connection is shown, and which of them each of their members is in.
    private readonly Dictionary<uint, ShownGuild> _shown = [];
    private readonly Dictionary<uint, ShownGuild> _guildOf = [];

    private readonly GuildInvitations _invitations = new();

    public GuildSystem(IGuildStore store, FriendSystem presence, IOptions<GuildOptions> options)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(presence);
        ArgumentNullException.ThrowIfNull(options);
        _store = store;
        _presence = presence;
        _options = options.Value;
        _presence.PresenceChanged += PresenceChanged;
    }

    /// <summary>
    /// Tells a player entering a lobby of its first character's guild, unless it was told
    /// already, and asks it about an invitation it has not answered.
    /// </summary>
    internal async ValueTask SyncAsync(ClientSession session, uint characterId, CancellationToken cancellationToken) =>
        await InOrderAsync(async () =>
        {
            lock (_lock)
            {
                if (_told.Contains(session))
                {
                    AskLocked(session);
                    return true;
                }
            }

            var guild = await _store.FindByMemberAsync(characterId, cancellationToken).ConfigureAwait(false);
            lock (_lock)
            {
                if (!FriendSystem.OwnsPanel(session, characterId))
                {
                    return false;
                }

                if (guild is null)
                {
                    _told.Add(session);
                    session.Send(new PcNotifyChange(PcNotifyChange.ForgetGuild, characterId));
                }
                else
                {
                    ShowLocked(session, guild);
                }

                AskLocked(session);
                return true;
            }
        }, cancellationToken).ConfigureAwait(false);

    /// <summary>Founds a guild for a player's first character, and shows the player the guild.</summary>
    internal ValueTask<GuildFounding> FoundAsync(ClientSession session, uint characterId, string name, CancellationToken cancellationToken) =>
        InOrderAsync(async () =>
        {
            if (!FriendSystem.OwnsPanel(session, characterId))
            {
                return new GuildFounding(GuildOutcome.NoSuchCharacter);
            }

            var founding = await _store.FoundAsync(characterId, name, cancellationToken).ConfigureAwait(false);
            lock (_lock)
            {
                if (founding.Guild is { } guild)
                {
                    EnterLocked(session, characterId, guild);
                }
            }

            return founding;
        }, cancellationToken);

    /// <summary>
    /// Invites the player of a character, by its name, into the guild of <paramref name="characterId"/>.
    /// Whether the guild has room, and whether the player left another too lately, is found when it accepts.
    /// </summary>
    internal ValueTask<InviteToGuildResult> InviteAsync(
        ClientSession session, uint characterId, PqInvitingGuild request, CancellationToken cancellationToken) =>
        InOrderAsync(async () =>
        {
            if (await _store.FindByMemberAsync(characterId, cancellationToken).ConfigureAwait(false) is not { } guild
                || guild.GuildId != request.GuildId || guild.Find(characterId) is not { } inviter || !inviter.Grade.May(GuildRights.Invite))
            {
                return InviteToGuildResult.Failed;
            }

            if (_presence.FindOnline(request.CharacterName) is not { } invited)
            {
                return InviteToGuildResult.NotOnline;
            }

            if (await _store.FindByMemberAsync(invited.CharacterId, cancellationToken).ConfigureAwait(false) is { } theirs)
            {
                return theirs.GuildId == guild.GuildId ? InviteToGuildResult.Failed : InviteToGuildResult.InAnotherGuild;
            }

            lock (_lock)
            {
                // A client has a guild for its first character alone, so its second can join none.
                if (!FriendSystem.OwnsPanel(invited.Session, invited.CharacterId))
                {
                    return InviteToGuildResult.Failed;
                }

                if (_invitations.Add(invited.Session, guild, inviter))
                {
                    AskLocked(invited.Session);
                }
            }

            return InviteToGuildResult.Invited;
        }, cancellationToken);

    /// <summary>
    /// Takes a player's answer to an invitation, tells it and those who invited it what came
    /// of it, and asks it about the next. Returns whether its first character joined the guild.
    /// </summary>
    internal ValueTask<bool> AnswerAsync(ClientSession session, uint characterId, PaInvitingGuild answer, CancellationToken cancellationToken) =>
        InOrderAsync(async () =>
        {
            GuildInvitation? invitation;
            lock (_lock)
            {
                if (!FriendSystem.OwnsPanel(session, characterId))
                {
                    return false;
                }

                invitation = _invitations.Take(session, answer.GuildId);
                if (invitation is null)
                {
                    // The client can still ask about one it was sent before, on another login too.
                    if (answer.Accept)
                    {
                        TellOutsideMatchLocked(session, new PcInvitedGuild(_guildOf.ContainsKey(characterId)
                            ? GuildInvitationResult.YouAreInGuildAlready
                            : GuildInvitationResult.YouCannotJoin));
                    }

                    return false;
                }

                if (!answer.Accept)
                {
                    TellInvitersLocked(invitation, GuildInvitationResult.Refused);
                    AskLocked(session);
                    return false;
                }
            }

            GuildChange? change = null;
            try
            {
                change = await _store.JoinAsync(invitation.GuildId, characterId, Unhurried).ConfigureAwait(false);
                return change.Outcome == GuildOutcome.Done;
            }
            finally
            {
                lock (_lock)
                {
                    EndLocked(session, characterId, invitation, change);
                }
            }
        }, cancellationToken);

    /// <summary>
    /// Takes a player's first character out of its guild. Its client forgets the guild once it
    /// is answered, and until then is sent nothing more of it.
    /// </summary>
    internal ValueTask<GuildOutcome> LeaveGuildAsync(uint characterId, CancellationToken cancellationToken) =>
        InOrderAsync(async () =>
        {
            var change = await _store.LeaveAsync(characterId, Unhurried).ConfigureAwait(false);
            if (change.Outcome is GuildOutcome.Done or GuildOutcome.Closed)
            {
                lock (_lock)
                {
                    HideLocked(characterId);
                    ShowChangeLocked(change.Guild, members: true);
                }
            }

            return change.Outcome;
        }, cancellationToken);

    /// <summary>Takes another member out of the guild of <paramref name="actorId"/>, and tells its player.</summary>
    internal ValueTask<GuildOutcome> ExpelAsync(uint actorId, uint targetId, CancellationToken cancellationToken) =>
        InOrderAsync(async () =>
        {
            var change = await _store.ExpelAsync(actorId, targetId, Unhurried).ConfigureAwait(false);
            if (change.Outcome == GuildOutcome.Done)
            {
                lock (_lock)
                {
                    // Either makes its client forget the guild, the second without a word.
                    HideLocked(targetId)?.Send(IsInMatch(targetId)
                        ? new PcNotifyChange(PcNotifyChange.ForgetGuild, targetId)
                        : new PrQuitGuild(QuitGuildResult.Expelled, targetId));
                    ShowChangeLocked(change.Guild, members: true);
                }
            }

            return change.Outcome;
        }, cancellationToken);

    /// <summary>Moves another member of the guild of <paramref name="actorId"/> one grade up or down.</summary>
    internal ValueTask<GuildOutcome> ChangeGradeAsync(uint actorId, uint targetId, bool promote, CancellationToken cancellationToken) =>
        ChangeAsync(() => _store.ChangeGradeAsync(actorId, targetId, promote, Unhurried), cancellationToken);

    /// <summary>Hands the guild of <paramref name="actorId"/>, its master, over to another member.</summary>
    internal ValueTask<GuildOutcome> HandOverAsync(uint actorId, uint targetId, CancellationToken cancellationToken) =>
        ChangeAsync(() => _store.HandOverAsync(actorId, targetId, Unhurried), cancellationToken);

    /// <summary>Changes the notice of the guild of <paramref name="actorId"/>.</summary>
    internal ValueTask<GuildOutcome> SetNoticeAsync(uint actorId, string notice, CancellationToken cancellationToken) =>
        InOrderAsync(async () =>
        {
            var change = await _store.SetNoticeAsync(actorId, notice, Unhurried).ConfigureAwait(false);
            lock (_lock)
            {
                if (change.Guild is { } guild && _shown.TryGetValue(guild.GuildId, out var shown))
                {
                    PutLocked(shown, guild);
                    TellLocked(shown, new PcUpdateGuildMessage(guild.Notice));
                }
            }

            return change.Outcome;
        }, cancellationToken);

    /// <summary>Tells a player what a match it played earned its guild. The guild's new total is told apart, to every member.</summary>
    internal void PointsEarned(uint characterId, uint points)
    {
        lock (_lock)
        {
            if (_guildOf.TryGetValue(characterId, out var shown))
            {
                shown.SessionOf(characterId)?.Send(new PcAffectGP(0, points));
            }
        }
    }

    /// <summary>
    /// Shows every guild shown to someone its place and points, if they changed. Called after
    /// a match earned some guild points, or a guild closed, which can move any other's place.
    /// </summary>
    internal async Task ShowStandingsAsync() =>
        await InOrderAsync(async () =>
        {
            uint[] shownIds;
            lock (_lock)
            {
                shownIds = [.. _shown.Keys];
            }

            if (shownIds.Length == 0)
            {
                return false;
            }

            var standings = await _store.StandingsAsync(shownIds, Unhurried).ConfigureAwait(false);
            lock (_lock)
            {
                foreach (var (guildId, standing) in standings)
                {
                    if (_shown.TryGetValue(guildId, out var shown))
                    {
                        PutLocked(shown, shown.Guild with { Place = standing.Place, Points = standing.Points });
                    }
                }
            }

            return true;
        }, Unhurried).ConfigureAwait(false);

    /// <summary>
    /// Sends a member's chat line to every other member shown the guild, wherever they are.
    /// The client shows such a line to whoever is sent it, in the guild or not. Returns false
    /// when the character is in no guild.
    /// </summary>
    internal bool TellOthers(uint characterId, PcChatMsg line)
    {
        lock (_lock)
        {
            if (!_guildOf.TryGetValue(characterId, out var shown))
            {
                return false;
            }

            TellLocked(shown, line, except: shown.SessionOf(characterId));
            return true;
        }
    }

    /// <summary>The connection playing a character, or null when it is not online.</summary>
    internal ClientSession? PlayerOf(uint characterId) => _presence.PresenceOf(characterId)?.Session;

    /// <summary>Shows a character's guild the level it has reached. A character in no guild shown, or already at the level, changes nothing.</summary>
    internal void LevelChanged(uint characterId, ushort level)
    {
        lock (_lock)
        {
            if (ChangeLocked(characterId, member => member with { Level = level }) is { } shown)
            {
                // The client draws its list again for a new level, but without where the members
                // are, which it draws only when it is told who is online.
                TellLocked(shown, new PcFriendLevelUpdate(characterId, level, LevelUpdateList.Guild));
                TellOnlineLocked(shown);
            }
        }
    }

    /// <summary>Shows a character's guild the name it was renamed to.</summary>
    internal void Rename(uint characterId, string name)
    {
        lock (_lock)
        {
            if (ChangeLocked(characterId, member => member with { Name = name }) is { } shown)
            {
                TellLocked(shown, new PcUpdateGuild(InfoOf(shown.Guild)));
            }
        }
    }

    /// <summary>Forgets a connection that closed or no longer plays the character it was told for, and its invitations.</summary>
    internal void Leave(ClientSession session)
    {
        lock (_lock)
        {
            _invitations.TakeAll(session);
            if (_told.Remove(session) && _shown.Values.FirstOrDefault(shown => shown.Sessions.Contains(session)) is { } left)
            {
                HideLocked(left, session);
            }
        }
    }

    public void Dispose()
    {
        _presence.PresenceChanged -= PresenceChanged;
        _operations.Dispose();
    }

    // A change to a guild concerns more than the player who asked for it: once begun it is
    // finished and told, even if that player is gone by then.
    private static CancellationToken Unhurried => CancellationToken.None;

    private async ValueTask<T> InOrderAsync<T>(Func<ValueTask<T>> operation, CancellationToken cancellationToken)
    {
        await _operations.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await operation().ConfigureAwait(false);
        }
        finally
        {
            _operations.Release();
        }
    }

    // Makes a change between members that takes none in or out, and shows it to all of them.
    private ValueTask<GuildOutcome> ChangeAsync(Func<ValueTask<GuildChange>> make, CancellationToken cancellationToken) =>
        InOrderAsync(async () =>
        {
            var change = await make().ConfigureAwait(false);
            lock (_lock)
            {
                ShowChangeLocked(change.Guild, members: false);
            }

            return change.Outcome;
        }, cancellationToken);

    // Shows a connection the guild as it was just read, which is then what everyone else
    // shown it is told changes of.
    private void ShowLocked(ClientSession session, Guild guild)
    {
        _told.Add(session);
        if (!_shown.TryGetValue(guild.GuildId, out var shown))
        {
            shown = new ShownGuild(guild);
            _shown.Add(guild.GuildId, shown);
        }

        PutLocked(shown, guild);
        shown.Sessions.Add(session);
        session.Send(new PcUpdateGuild(InfoOf(guild)));
        session.Send(new PcUpdateGuildRank(guild.Place, guild.Points));
        session.Send(OnlineOf(guild));
    }

    // Shows a guild a change was made to, if it was, to everyone shown it. The client draws
    // its list again with where the members are, but learns who is online only when told.
    private void ShowChangeLocked(Guild? guild, bool members)
    {
        if (guild is null || !_shown.TryGetValue(guild.GuildId, out var shown))
        {
            return;
        }

        PutLocked(shown, guild);
        TellLocked(shown, new PcUpdateGuild(InfoOf(guild)));
        if (members)
        {
            TellOnlineLocked(shown);
        }
    }

    // Shows a guild to the player whose first character has just joined or founded it, after
    // those in it already. Its other invitations are over.
    private void EnterLocked(ClientSession session, uint characterId, Guild guild)
    {
        ShowChangeLocked(guild, members: true);
        foreach (var other in _invitations.TakeAll(session))
        {
            TellInvitersLocked(other, GuildInvitationResult.InGuildAlready);
        }

        if (FriendSystem.OwnsPanel(session, characterId))
        {
            ShowLocked(session, guild);
        }
    }

    // Ends an invitation a player accepted: change is what came of it, or null when it failed.
    private void EndLocked(ClientSession session, uint characterId, GuildInvitation invitation, GuildChange? change)
    {
        var (toInviter, toInvited) = change?.Outcome switch
        {
            GuildOutcome.Done => (GuildInvitationResult.Accepted, GuildInvitationResult.YouJoined),
            GuildOutcome.InGuildAlready => (GuildInvitationResult.InGuildAlready, GuildInvitationResult.YouAreInGuildAlready),
            GuildOutcome.Full => (GuildInvitationResult.GuildFull, GuildInvitationResult.GuildYouJoinIsFull),
            GuildOutcome.LeftLately => (GuildInvitationResult.LeftGuildLately, GuildInvitationResult.YouLeftGuildLately),
            _ => (GuildInvitationResult.Failed, GuildInvitationResult.YouCannotJoin),
        };
        if (change?.Guild is { } guild)
        {
            EnterLocked(session, characterId, guild);
        }

        TellInvitersLocked(invitation, toInviter);
        TellOutsideMatchLocked(session, new PcInvitedGuild(toInvited));
        AskLocked(session);
    }

    // Asks a player about the first invitation it has not answered. Only the lobby's and the
    // rooms' screens ask at once: a player elsewhere is asked when it comes to one of them.
    private void AskLocked(ClientSession session)
    {
        if (_invitations.FirstOf(session) is { } invitation && LocationOf(session) is FriendLocation.Lobby or FriendLocation.Room)
        {
            session.Send(new PcInvitingGuild(invitation.GuildId, invitation.InviterName, invitation.GuildName));
        }
    }

    // Tells those who invited a player what came of it, as long as they are in the guild and online.
    private void TellInvitersLocked(GuildInvitation invitation, GuildInvitationResult result)
    {
        foreach (var inviterId in invitation.InviterIds)
        {
            if (_shown.TryGetValue(invitation.GuildId, out var shown) && shown.SessionOf(inviterId) is { } inviter)
            {
                TellOutsideMatchLocked(inviter, new PcInvitedGuild(result));
            }
        }
    }

    private void TellOutsideMatchLocked(ClientSession session, IPacket dialog)
    {
        if (!IsInMatch(LocationOf(session)))
        {
            session.Send(dialog);
        }
    }

    private bool IsInMatch(uint characterId) => IsInMatch(_presence.PresenceOf(characterId)?.Location);

    private static bool IsInMatch(FriendLocation? location) => location is FriendLocation.Game or FriendLocation.Result;

    private FriendLocation? LocationOf(ClientSession session) =>
        session.SelectedCharacterIds is [var first, ..] ? _presence.PresenceOf(first)?.Location : null;

    // Shows the player of a character that is out of its guild no more of it. Null when none was shown it.
    private ClientSession? HideLocked(uint characterId)
    {
        if (!_guildOf.TryGetValue(characterId, out var shown) || shown.SessionOf(characterId) is not { } session)
        {
            return null;
        }

        HideLocked(shown, session);
        return session;
    }

    private void HideLocked(ShownGuild shown, ClientSession session)
    {
        shown.Sessions.Remove(session);
        if (shown.Sessions.Count == 0)
        {
            _shown.Remove(shown.Guild.GuildId);
            ForgetMembersLocked(shown.Guild);
        }
    }

    // Takes a guild as it is now in place of what was last shown of it. Its place and points
    // change apart from anything its members do, so whoever finds them changed tells them.
    private void PutLocked(ShownGuild shown, Guild guild)
    {
        if ((guild.Place, guild.Points) != (shown.Guild.Place, shown.Guild.Points))
        {
            TellLocked(shown, new PcUpdateGuildRank(guild.Place, guild.Points));
        }

        ForgetMembersLocked(shown.Guild);
        shown.Guild = guild;
        foreach (var member in guild.Members)
        {
            _guildOf[member.CharacterId] = shown;
        }
    }

    private void ForgetMembersLocked(Guild guild)
    {
        foreach (var member in guild.Members)
        {
            _guildOf.Remove(member.CharacterId);
        }
    }

    // Changes a member of a guild shown to someone. Null when it is in none, or the change is none.
    private ShownGuild? ChangeLocked(uint characterId, Func<GuildMemberRecord, GuildMemberRecord> change)
    {
        if (!_guildOf.TryGetValue(characterId, out var shown) || shown.Guild.Find(characterId) is not { } member)
        {
            return null;
        }

        var changed = change(member);
        if (changed == member)
        {
            return null;
        }

        shown.Guild = shown.Guild.With(changed);
        return shown;
    }

    // Raised outside the friends' lock, for each character that came online, went or moved.
    // A player come to a room, or back to it from a match, is on a new screen; one come to a
    // lobby is asked as it enters, when its client is there too.
    private void PresenceChanged(uint characterId)
    {
        lock (_lock)
        {
            if (_guildOf.TryGetValue(characterId, out var shown))
            {
                TellOnlineLocked(shown);
            }

            if (_presence.PresenceOf(characterId) is (var session, FriendLocation.Room) && FriendSystem.OwnsPanel(session, characterId))
            {
                AskLocked(session);
            }
        }
    }

    private void TellOnlineLocked(ShownGuild shown) => TellLocked(shown, OnlineOf(shown.Guild));

    private static void TellLocked(ShownGuild shown, IPacket packet, ClientSession? except = null)
    {
        foreach (var session in shown.Sessions)
        {
            if (session != except)
            {
                session.Send(packet);
            }
        }
    }

    private PcNotifyConnect OnlineOf(Guild guild) => new(
    [
        .. guild.Members.Select(member => (member.CharacterId, Presence: _presence.PresenceOf(member.CharacterId)))
            .Where(member => member.Presence is not null)
            .Select(member => new OnlineGuildMember(member.CharacterId, member.Presence!.Value.Location.ToString())),
    ]);

    // The guild as the client is sent it, each grade a group, the highest first.
    private GuildInfo InfoOf(Guild guild) => new(
        guild.GuildId,
        guild.Name,
        guild.Notice,
        guild.Master.CharacterId,
        [.. Enum.GetValues<GuildGrade>().OrderDescending().Select(grade => new GuildGroup(GroupOf(grade), _options.GroupNames[grade], grade.Rights()))],
        [.. guild.Members.Select(member => new GuildMember(member.CharacterId, GroupOf(member.Grade), member.Name, member.Level))]);

    private static uint GroupOf(GuildGrade grade) => (uint)grade + 1;

    /// <summary>A guild as those shown it last saw it, and the connections shown it.</summary>
    private sealed class ShownGuild(Guild guild)
    {
        public Guild Guild { get; set; } = guild;

        public HashSet<ClientSession> Sessions { get; } = [];

        /// <summary>The connection shown the guild for a character, or null when there is none.</summary>
        public ClientSession? SessionOf(uint characterId) => Sessions.FirstOrDefault(session => FriendSystem.OwnsPanel(session, characterId));
    }
}
