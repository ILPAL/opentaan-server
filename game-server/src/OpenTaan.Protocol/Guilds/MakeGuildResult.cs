namespace OpenTaan.Protocol.Guilds;

/// <summary>The answer to <see cref="PqMakeGuild"/>. The client has a message for each.</summary>
public enum MakeGuildResult : uint
{
    Made = 0,

    /// <summary>Not made, for a reason with no message of its own.</summary>
    Failed = 1,

    LevelTooLow = 2,
    NotEnoughGold = 3,
    NameTaken = 4,
    AlreadyInGuild = 5,
}
