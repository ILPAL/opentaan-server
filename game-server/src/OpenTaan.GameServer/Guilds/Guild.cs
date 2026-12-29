using OpenTaan.Protocol.Guilds;

namespace OpenTaan.GameServer.Guilds;

/// <summary>A member of a guild, with its character's name and level as they are now.</summary>
public sealed record GuildMemberRecord(uint CharacterId, string Name, ushort Level, GuildGrade Grade, DateTimeOffset JoinedAt);

/// <summary>A guild as it is kept, and what its members may do to it.</summary>
/// <remarks>
/// Each change here only says what the guild would be after it, or why it is refused. Every
/// store makes its changes through these, one at a time for each guild, so all of them hold
/// to the same rules.
/// </remarks>
/// <param name="GuildId">The guild's id.</param>
/// <param name="Name">Its name.</param>
/// <param name="Notice">Its notice, or empty.</param>
/// <param name="Points">Its points.</param>
/// <param name="Place">Its place among the guilds by points when it was read, from 1. Of guilds with as many, the older comes first.</param>
/// <param name="Members">Its members, the longest in it first. One of them, and only one, is its master.</param>
public sealed record Guild(uint GuildId, string Name, string Notice, uint Points, uint Place, IReadOnlyList<GuildMemberRecord> Members)
{
    /// <summary>The most UTF-16 code units a notice can have: what the client's box holds.</summary>
    public const int LongestNotice = 100;

    /// <summary>The guild's master.</summary>
    public GuildMemberRecord Master => Members.Single(member => member.Grade == GuildGrade.Master);

    /// <summary>The member with this character id, or null when the character is not in the guild.</summary>
    public GuildMemberRecord? Find(uint characterId) => Members.FirstOrDefault(member => member.CharacterId == characterId);

    internal GuildChange Leave(uint characterId)
    {
        if (Find(characterId) is not { } leaving)
        {
            return new GuildChange(GuildOutcome.NotInGuild);
        }

        if (leaving.Grade != GuildGrade.Master)
        {
            return GuildChange.Done(Without(leaving));
        }

        return new GuildChange(Members.Count == 1 ? GuildOutcome.Closed : GuildOutcome.MustHandOver);
    }

    internal GuildChange Expel(uint actorId, uint targetId) => Change(actorId, targetId, GuildRights.Expel, (actor, target) =>
        target.Grade == GuildGrade.Master ? new GuildChange(GuildOutcome.IsMaster)
        : actor.Grade <= target.Grade ? new GuildChange(GuildOutcome.NotAllowed)
        : GuildChange.Done(Without(target)));

    internal GuildChange ChangeGrade(uint actorId, uint targetId, bool promote) => Change(actorId, targetId, GuildRights.ChangeGrades, (actor, target) =>
        promote && target.Grade >= GuildGrade.Officer ? new GuildChange(GuildOutcome.OnlyMasterIsHigher)
        : actor.Grade <= target.Grade ? new GuildChange(GuildOutcome.NotAllowed)
        : !promote && target.Grade == GuildGrade.Member ? new GuildChange(GuildOutcome.LowestGrade)
        : GuildChange.Done(With(target with { Grade = promote ? target.Grade + 1 : target.Grade - 1 })));

    internal GuildChange HandOver(uint actorId, uint targetId) => Change(actorId, targetId, GuildRights.HandOver, (actor, target) =>
        target == actor ? new GuildChange(GuildOutcome.IsMaster)
        : GuildChange.Done(With(actor with { Grade = GuildGrade.Officer }).With(target with { Grade = GuildGrade.Master })));

    internal GuildChange SetNotice(uint actorId, string notice) =>
        Find(actorId) is not { } actor ? new GuildChange(GuildOutcome.NotInGuild)
        : !actor.Grade.May(GuildRights.EditNotice) ? new GuildChange(GuildOutcome.NotAllowed)
        : notice.Length > LongestNotice || notice.Contains('\0') ? new GuildChange(GuildOutcome.InvalidNotice)
        : GuildChange.Done(this with { Notice = notice });

    // A change one member makes about another, for which its grade needs a right.
    private GuildChange Change(uint actorId, uint targetId, GuildRights right, Func<GuildMemberRecord, GuildMemberRecord, GuildChange> change) =>
        Find(actorId) is not { } actor ? new GuildChange(GuildOutcome.NotInGuild)
        : !actor.Grade.May(right) ? new GuildChange(GuildOutcome.NotAllowed)
        : Find(targetId) is not { } target ? new GuildChange(GuildOutcome.NoSuchMember)
        : change(actor, target);

    private Guild Without(GuildMemberRecord leaving) => this with { Members = [.. Members.Where(member => member != leaving)] };

    internal Guild With(GuildMemberRecord changed) =>
        this with { Members = [.. Members.Select(member => member.CharacterId == changed.CharacterId ? changed : member)] };
}

/// <summary>What a character needs to found a guild or join one, the same in every store.</summary>
internal static class GuildEntry
{
    /// <summary>Why a character may not found a guild, or null when it may, its name aside.</summary>
    public static GuildOutcome? FoundingProblem(GuildOptions options, bool inGuild, ushort level, uint gold) =>
        inGuild ? GuildOutcome.InGuildAlready
        : level < options.MinimumLevel ? GuildOutcome.LevelTooLow
        : gold < options.FoundingCost ? GuildOutcome.NotEnoughGold
        : null;

    /// <summary>Why a character may not join a guild of <paramref name="members"/> members, or null when it may.</summary>
    public static GuildOutcome? JoiningProblem(GuildOptions options, bool inGuild, DateTimeOffset? leftAt, DateTimeOffset now, int members) =>
        inGuild ? GuildOutcome.InGuildAlready
        : leftAt is { } left && now - left < options.RejoinWait ? GuildOutcome.LeftLately
        : members >= options.MostMembers ? GuildOutcome.Full
        : null;
}
