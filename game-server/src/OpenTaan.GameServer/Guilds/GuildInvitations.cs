using OpenTaan.GameServer.Sessions;

namespace OpenTaan.GameServer.Guilds;

/// <summary>An invitation into a guild that its player has not answered.</summary>
/// <param name="GuildId">The guild.</param>
/// <param name="GuildName">The guild's name.</param>
/// <param name="InviterName">The first member who invited the player, whom the client names.</param>
internal sealed record GuildInvitation(uint GuildId, string GuildName, string InviterName)
{
    /// <summary>Every member who invited the player, and so waits to hear what it answers.</summary>
    public HashSet<uint> InviterIds { get; } = [];
}

/// <summary>The invitations each player has yet to answer, the oldest first. Used only under <see cref="GuildSystem"/>'s lock.</summary>
/// <remarks>
/// The client asks its player about an invitation in a dialog of the screen it is on, and
/// drops the dialog unanswered when it changes screen. So the invitations are kept here, one
/// for each guild, and the client is only ever sent the first, again on each new screen,
/// until the player answers or logs out.
/// </remarks>
internal sealed class GuildInvitations
{
    private readonly Dictionary<ClientSession, List<GuildInvitation>> _open = [];

    /// <summary>The invitation the player is to be asked about, or null when it has none.</summary>
    public GuildInvitation? FirstOf(ClientSession session) => _open.TryGetValue(session, out var open) ? open[0] : null;

    /// <summary>
    /// Invites the player into <paramref name="guild"/> for one of its members, and says
    /// whether the player is to be asked now: not when it has another invitation to answer,
    /// or this one already.
    /// </summary>
    public bool Add(ClientSession session, Guild guild, GuildMemberRecord inviter)
    {
        if (!_open.TryGetValue(session, out var open))
        {
            _open.Add(session, open = []);
        }

        var invitation = open.Find(invitation => invitation.GuildId == guild.GuildId);
        if (invitation is null)
        {
            invitation = new GuildInvitation(guild.GuildId, guild.Name, inviter.Name);
            open.Add(invitation);
        }

        // The first inviter of the first invitation is the only one there is nothing before.
        return invitation.InviterIds.Add(inviter.CharacterId) && invitation.InviterIds.Count == 1 && open.Count == 1;
    }

    /// <summary>Takes back the player's invitation into a guild, or null when it has none.</summary>
    public GuildInvitation? Take(ClientSession session, uint guildId)
    {
        if (!_open.TryGetValue(session, out var open) || open.Find(invitation => invitation.GuildId == guildId) is not { } taken)
        {
            return null;
        }

        open.Remove(taken);
        if (open.Count == 0)
        {
            _open.Remove(session);
        }

        return taken;
    }

    /// <summary>Takes back every invitation the player has.</summary>
    public IReadOnlyList<GuildInvitation> TakeAll(ClientSession session) => _open.Remove(session, out var open) ? open : [];
}
