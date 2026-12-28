namespace OpenTaan.Protocol.Guilds;

/// <summary>What the members of a <see cref="GuildGroup"/> may do. The client offers a player only what these allow.</summary>
/// <remarks>
/// The client also compares two groups' rights as numbers: it offers to expel a member, or
/// to move one up or down, only when the player's own number is the greater. So a group
/// above another must have rights that come to more.
/// </remarks>
[Flags]
public enum GuildRights : byte
{
    None = 0,

    /// <summary>Inviting characters into the guild.</summary>
    Invite = 0x01,

    /// <summary>Expelling members of lower groups.</summary>
    Expel = 0x04,

    /// <summary>Moving members of lower groups a grade up or down.</summary>
    ChangeGrades = 0x08,

    /// <summary>Changing the guild's notice.</summary>
    EditNotice = 0x10,

    /// <summary>Handing the guild over to another member.</summary>
    HandOver = 0x80,
}
