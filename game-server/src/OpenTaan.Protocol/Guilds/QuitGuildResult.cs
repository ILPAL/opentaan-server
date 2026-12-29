namespace OpenTaan.Protocol.Guilds;

/// <summary>How a member's leaving or expulsion ended. The client has a message for each, and shows nothing for any other.</summary>
public enum QuitGuildResult : uint
{
    /// <summary>The member left.</summary>
    Left = 0,

    /// <summary>The member was expelled.</summary>
    Expelled = 1,

    /// <summary>The member is still in the guild, for a reason with no message of its own.</summary>
    Failed = 2,

    /// <summary>The master cannot be expelled.</summary>
    IsMaster = 3,

    /// <summary>The player may not expel the member.</summary>
    NotAllowed = 4,
}
