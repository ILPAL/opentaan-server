namespace OpenTaan.Protocol.Guilds;

/// <summary>How an invitation into a guild ended, as <see cref="PcInvitedGuild"/> tells it.</summary>
/// <remarks>
/// The client has most of its messages twice, below 100 and from 100 up. Their wording fits
/// the player who invited in the first case and the one invited in the second, which is how
/// they are named here; the client itself draws no such line, and shows either to anyone.
/// </remarks>
public enum GuildInvitationResult : uint
{
    /// <summary>To the inviter: the character joined.</summary>
    Accepted = 0,

    /// <summary>To the inviter: the character could not be invited, for a reason with no message of its own.</summary>
    Failed = 1,

    /// <summary>To the inviter: the character refused.</summary>
    Refused = 2,

    /// <summary>To the inviter: the character is in a guild already.</summary>
    InGuildAlready = 3,

    /// <summary>To the inviter: the guild has as many members as it may.</summary>
    GuildFull = 4,

    /// <summary>To the inviter: the character left a guild too short a time ago.</summary>
    LeftGuildLately = 5,

    /// <summary>To the invited player: it joined.</summary>
    YouJoined = 100,

    /// <summary>To the invited player: it could not join, for a reason with no message of its own.</summary>
    YouCannotJoin = 101,

    /// <summary>To the invited player: it refused.</summary>
    YouRefused = 102,

    /// <summary>To the invited player: it is in a guild already.</summary>
    YouAreInGuildAlready = 103,

    /// <summary>To the invited player: the guild has as many members as it may.</summary>
    GuildYouJoinIsFull = 104,

    /// <summary>To the invited player: it left a guild too short a time ago.</summary>
    YouLeftGuildLately = 105,

    /// <summary>To the invited player: the character is not logged in.</summary>
    NotOnline = 106,
}
