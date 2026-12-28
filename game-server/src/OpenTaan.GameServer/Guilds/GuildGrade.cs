using OpenTaan.Protocol.Guilds;

namespace OpenTaan.GameServer.Guilds;

/// <summary>A member's grade in its guild, lowest first. Each is one of the groups the client lists the members under.</summary>
public enum GuildGrade
{
    Member,
    Officer,

    /// <summary>The guild's one master, who is made only by founding a guild or being handed it.</summary>
    Master,
}

/// <summary>What each grade may do.</summary>
internal static class GuildGrades
{
    /// <summary>
    /// The rights of <paramref name="grade"/>, as the client is sent them. It compares them
    /// as numbers too, so a higher grade's must come to more; see <see cref="GuildRights"/>.
    /// </summary>
    public static GuildRights Rights(this GuildGrade grade) => grade switch
    {
        GuildGrade.Master => GuildRights.Invite | GuildRights.Expel | GuildRights.ChangeGrades | GuildRights.EditNotice | GuildRights.HandOver,
        GuildGrade.Officer => GuildRights.Invite | GuildRights.Expel | GuildRights.EditNotice,
        GuildGrade.Member => GuildRights.None,
        _ => throw new ArgumentOutOfRangeException(nameof(grade), grade, "Not a grade."),
    };

    public static bool May(this GuildGrade grade, GuildRights right) => (grade.Rights() & right) == right;
}
