namespace OpenTaan.GameServer.Guilds;

/// <summary>What became of a change to a guild.</summary>
public enum GuildOutcome
{
    /// <summary>The change was made and kept.</summary>
    Done,

    /// <summary>The last member left, and the guild is no more.</summary>
    Closed,

    /// <summary>There is no such character.</summary>
    NoSuchCharacter,

    /// <summary>There is no such guild, or no longer.</summary>
    NoSuchGuild,

    /// <summary>The character is in a guild already.</summary>
    InGuildAlready,

    /// <summary>The character asking is in no guild.</summary>
    NotInGuild,

    /// <summary>The character the change is about is not in the guild of the one asking.</summary>
    NoSuchMember,

    /// <summary>The grade of the character asking does not allow it.</summary>
    NotAllowed,

    /// <summary>The name is not one the client would send.</summary>
    InvalidName,

    /// <summary>Another guild has the name.</summary>
    NameTaken,

    /// <summary>The character has not the level founding a guild takes.</summary>
    LevelTooLow,

    /// <summary>The character has not the gold founding a guild takes.</summary>
    NotEnoughGold,

    /// <summary>The guild has as many members as it may.</summary>
    Full,

    /// <summary>The character left a guild too short a time ago to join one.</summary>
    LeftLately,

    /// <summary>The master can be neither expelled nor handed its own guild.</summary>
    IsMaster,

    /// <summary>The master must hand its guild over before it leaves the other members.</summary>
    MustHandOver,

    /// <summary>The only grade above the member's is the master's, which has to be handed over.</summary>
    OnlyMasterIsHigher,

    /// <summary>There is no grade below the member's.</summary>
    LowestGrade,

    /// <summary>The notice is too long for the client's box, or cannot be kept.</summary>
    InvalidNotice,
}

/// <summary>What became of a change to a guild, and the guild after it.</summary>
/// <param name="Outcome">Whether the change was made, and if not, why.</param>
/// <param name="Guild">The guild as it is after a change that was made; null after one refused, and for a guild closed.</param>
public sealed record GuildChange(GuildOutcome Outcome, Guild? Guild = null)
{
    internal static GuildChange Done(Guild guild) => new(GuildOutcome.Done, guild);
}

/// <summary>Where a guild stands among the guilds.</summary>
/// <param name="Place">Its place by points, from 1. Of guilds with as many, the older comes first.</param>
/// <param name="Points">Its points.</param>
public readonly record struct GuildStanding(uint Place, uint Points);

/// <summary>What became of founding a guild.</summary>
/// <param name="Outcome">Whether the guild was founded, and if not, why.</param>
/// <param name="Guild">The guild, when it was founded.</param>
/// <param name="GoldLeft">The gold the founder has left, when it was.</param>
public sealed record GuildFounding(GuildOutcome Outcome, Guild? Guild = null, uint? GoldLeft = null);
