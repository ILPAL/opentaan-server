using Microsoft.Extensions.Options;
using OpenTaan.GameServer.Friends;
using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol;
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

    /// <summary>Tells a player entering a lobby of its first character's guild, unless it was told already.</summary>
    internal ValueTask SyncAsync(ClientSession session, uint characterId, CancellationToken cancellationToken) =>
        InOrderAsync(async () =>
        {
            lock (_lock)
            {
                if (_told.Contains(session))
                {
                    return;
                }
            }

            var guild = await _store.FindByMemberAsync(characterId, cancellationToken).ConfigureAwait(false);
            lock (_lock)
            {
                if (!FriendSystem.OwnsPanel(session, characterId))
                {
                    return;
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
            }
        }, cancellationToken);

    /// <summary>Founds a guild for a player's first character, and shows the player the guild.</summary>
    internal async ValueTask<GuildFounding> FoundAsync(ClientSession session, uint characterId, string name, CancellationToken cancellationToken)
    {
        var founding = new GuildFounding(GuildOutcome.NoSuchCharacter);
        await InOrderAsync(async () =>
        {
            if (!FriendSystem.OwnsPanel(session, characterId))
            {
                return;
            }

            founding = await _store.FoundAsync(characterId, name, cancellationToken).ConfigureAwait(false);
            lock (_lock)
            {
                if (founding.Guild is { } guild && FriendSystem.OwnsPanel(session, characterId))
                {
                    ShowLocked(session, guild);
                }
            }
        }, cancellationToken).ConfigureAwait(false);
        return founding;
    }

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

    /// <summary>Forgets a connection that closed or no longer plays the character it was told for.</summary>
    internal void Leave(ClientSession session)
    {
        lock (_lock)
        {
            if (!_told.Remove(session) || _shown.Values.FirstOrDefault(shown => shown.Sessions.Contains(session)) is not { } left)
            {
                return;
            }

            left.Sessions.Remove(session);
            if (left.Sessions.Count == 0)
            {
                _shown.Remove(left.Guild.GuildId);
                ForgetMembersLocked(left.Guild);
            }
        }
    }

    public void Dispose()
    {
        _presence.PresenceChanged -= PresenceChanged;
        _operations.Dispose();
    }

    private async ValueTask InOrderAsync(Func<Task> operation, CancellationToken cancellationToken)
    {
        await _operations.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await operation().ConfigureAwait(false);
        }
        finally
        {
            _operations.Release();
        }
    }

    // Shows a connection the guild as it was just read, which is then what everyone else
    // shown it is told changes of.
    private void ShowLocked(ClientSession session, Guild guild)
    {
        _told.Add(session);
        if (_shown.TryGetValue(guild.GuildId, out var shown))
        {
            ForgetMembersLocked(shown.Guild);
            shown.Guild = guild;
        }
        else
        {
            shown = new ShownGuild(guild);
            _shown.Add(guild.GuildId, shown);
        }

        foreach (var member in guild.Members)
        {
            _guildOf[member.CharacterId] = shown;
        }

        shown.Sessions.Add(session);
        session.Send(new PcUpdateGuild(InfoOf(guild)));
        session.Send(new PcUpdateGuildRank(guild.Place, guild.Points));
        session.Send(OnlineOf(guild));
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
    private void PresenceChanged(uint characterId)
    {
        lock (_lock)
        {
            if (_guildOf.TryGetValue(characterId, out var shown))
            {
                TellOnlineLocked(shown);
            }
        }
    }

    private void TellOnlineLocked(ShownGuild shown) => TellLocked(shown, OnlineOf(shown.Guild));

    private static void TellLocked(ShownGuild shown, IPacket packet)
    {
        foreach (var session in shown.Sessions)
        {
            session.Send(packet);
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
    }
}
