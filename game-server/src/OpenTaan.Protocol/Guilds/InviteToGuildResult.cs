namespace OpenTaan.Protocol.Guilds;

/// <summary>The answer to <see cref="PqInvitingGuild"/>. The client has a message for each.</summary>
public enum InviteToGuildResult : uint
{
    Invited = 0,

    /// <summary>Not invited, for a reason with no message of its own.</summary>
    Failed = 1,

    /// <summary>No character of that name is logged in.</summary>
    NotOnline = 2,

    /// <summary>The character belongs to another guild.</summary>
    InAnotherGuild = 3,
}
