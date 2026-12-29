namespace OpenTaan.Protocol.Guilds;

/// <summary>The answer to <see cref="PqGuildMemberGrade"/>. The client has a message for each but success.</summary>
public enum GuildMemberGradeResult : uint
{
    Changed = 0,

    /// <summary>Not changed, for a reason with no message of its own.</summary>
    Failed = 1,

    /// <summary>The only grade above the member's is the master's, which has to be handed over.</summary>
    OnlyMasterIsHigher = 2,
}
