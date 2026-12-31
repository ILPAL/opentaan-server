using OpenTaan.GameServer.Quests;
using OpenTaan.Protocol.Results;
using OpenTaan.Protocol.Rooms;

namespace OpenTaan.GameServer.Matches;

/// <summary>How a character's part in a match ended.</summary>
public enum MatchEnding
{
    /// <summary>Its player saw the match to its end, its character alive or a ghost.</summary>
    Played,

    /// <summary>Its player gave up while the character was still in play, and saw the match to its end.</summary>
    GaveUp,

    /// <summary>Its player left the room before the match ended.</summary>
    Left,
}

/// <summary>The medal increments a character earned in one match.</summary>
/// <param name="Force">The award for damage dealt.</param>
/// <param name="Kill">The award for kills.</param>
/// <param name="Support">The award for support given.</param>
public readonly record struct MedalAwards(byte Force, byte Kill, byte Support);

/// <summary>How a match between teams started. Unequal sides have no common team size.</summary>
public sealed record MatchTeams(GameMode Mode, ushort PickedMap, ushort PlayedMap, byte? TeamSize);

/// <summary>What a character did for its quests in a match it finished. A mission has no teams.</summary>
public sealed record QuestDeeds(MatchTeams? Teams, ushort Weapon, byte Kills, uint BoxesByGhost, uint BoxesByShot, bool WithFriend);

/// <summary>What a match paid one character that started it.</summary>
/// <param name="CharacterId">The character.</param>
/// <param name="Slot">The slot it played in, whose team it played for.</param>
/// <param name="Ending">How its part in the match ended.</param>
/// <param name="Won">
/// Whether the match counts as won for it: its team's result, as its client counts it, or
/// lost for a character whose player left, whose client counts nothing.
/// </param>
/// <param name="Experience">The experience it was paid.</param>
/// <param name="Gold">The gold it was paid.</param>
public sealed record MatchPayment(uint CharacterId, byte Slot, MatchEnding Ending, bool Won, uint Experience, uint Gold)
{
    /// <summary>What counts for its quests, if it played to the end.</summary>
    public QuestDeeds? Deeds { get; init; }

    /// <summary>The medal increments shown in the result row.</summary>
    public MedalAwards Medals { get; init; }

    /// <summary>The points it earned the guild its character is in when the match is kept, if it is in one.</summary>
    public uint GuildPoints { get; init; }

    /// <summary>The part of this payment shown as an accessory bonus in the result row.</summary>
    internal ResultBonus? AccessoryBonus { get; init; }

    /// <summary>The part of this payment a Super room adds, shown as an accessory bonus of its own in the result row.</summary>
    internal ResultBonus? SuperRoomBonus { get; init; }

    /// <summary>The part of this payment shown as a medal bonus in the result row.</summary>
    internal ResultBonus? MvpBonus { get; init; }

    /// <summary>The part of this payment shown as a friendship bonus in the result row.</summary>
    internal ResultBonus? FriendshipBonus { get; init; }

    internal IReadOnlyList<ResultBonus> Bonuses => [.. new[] { AccessoryBonus, SuperRoomBonus, FriendshipBonus, MvpBonus }.OfType<ResultBonus>()];
}

/// <summary>Points a pair of characters earned by finishing the match on the same team.</summary>
/// <remarks>The store credits this only when the two characters are soulmates. The lower id comes first.</remarks>
public readonly record struct SoulMateAward(uint FirstCharacterId, uint SecondCharacterId, uint Points);

/// <summary>A match that has ended, and what it paid each character that started it, to be kept once.</summary>
/// <param name="MatchId">The match, which no other match shares.</param>
/// <param name="RoomNumber">The room it was played in.</param>
/// <param name="ChannelId">The channel of that room.</param>
/// <param name="MapId">The map it was played on, or a mission's own number in a mission.</param>
/// <param name="MissionDifficulty">The difficulty a mission was played at; null in a match between teams.</param>
/// <param name="WinningTeam">The team that won.</param>
/// <param name="Started">When it started.</param>
/// <param name="Ended">When it ended.</param>
/// <param name="Payments">What it paid each character that started it, one entry for each.</param>
public sealed record MatchRecord(
    Guid MatchId,
    ushort RoomNumber,
    ushort ChannelId,
    ushort MapId,
    byte? MissionDifficulty,
    byte WinningTeam,
    DateTimeOffset Started,
    DateTimeOffset Ended,
    IReadOnlyList<MatchPayment> Payments)
{
    /// <summary>The offers shown on the result screen, kept with the base match payment.</summary>
    public IReadOnlyList<MatchCardOffer> Cards { get; init; } = [];

    /// <summary>Same-team pair awards to check and credit when the match is first kept.</summary>
    public IReadOnlyList<SoulMateAward> SoulMateAwards { get; init; } = [];

    /// <summary>The quests to count the match towards, if the host offers any.</summary>
    public QuestBook? Quests { get; init; }
}
