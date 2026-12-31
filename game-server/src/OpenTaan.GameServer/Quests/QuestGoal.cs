using System.Text.Json.Serialization;
using OpenTaan.Protocol.Quests;
using OpenTaan.Protocol.Rooms;

namespace OpenTaan.GameServer.Quests;

/// <summary>One thing a character must do to complete a quest.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(PlayMatchesGoal), "playMatches")]
[JsonDerivedType(typeof(PlayMapGoal), "playMap")]
[JsonDerivedType(typeof(PlayWeaponGoal), "playWeapon")]
[JsonDerivedType(typeof(PlayWithFriendGoal), "playWithFriend")]
[JsonDerivedType(typeof(CatchItemBoxesGoal), "catchItemBoxes")]
[JsonDerivedType(typeof(KillGoal), "kill")]
[JsonDerivedType(typeof(EarnGuildPointsGoal), "earnGuildPoints")]
[JsonDerivedType(typeof(ReachLevelGoal), "reachLevel")]
[JsonDerivedType(typeof(ShowEmotionGoal), "showEmotion")]
public abstract record QuestGoal;

/// <summary>A goal met by doing something a given number of times.</summary>
public abstract record TimesGoal(ushort Times) : QuestGoal;

/// <summary>Play matches to the end, winning them when required.</summary>
/// <remarks>With neither mode nor team size set, missions count too. Clearing one counts as a win.</remarks>
public sealed record PlayMatchesGoal(ushort Times, bool MustWin = false, GameMode? Mode = null, byte? TeamSize = null) : TimesGoal(Times);

/// <summary>Play matches between teams on a particular map or random pick.</summary>
public sealed record PlayMapGoal(ushort Map, ushort Times, bool MustWin = false) : TimesGoal(Times);

/// <summary>Play matches with a particular weapon.</summary>
public sealed record PlayWeaponGoal(ushort Weapon, ushort Times, bool MustWin = false) : TimesGoal(Times);

/// <summary>Play matches with a friend on either team.</summary>
public sealed record PlayWithFriendGoal(ushort Times) : TimesGoal(Times);

/// <summary>Catch item boxes in matches between teams.</summary>
public sealed record CatchItemBoxesGoal(ItemBoxCatch By, ushort Times) : TimesGoal(Times)
{
    internal static bool Allows(ItemBoxCatch by) => by is ItemBoxCatch.Ghost or ItemBoxCatch.Shot;
}

/// <summary>Kill other players or mission enemies.</summary>
public sealed record KillGoal(ushort Times) : TimesGoal(Times);

/// <summary>Earn points for the character's guild.</summary>
public sealed record EarnGuildPointsGoal(ushort Points) : QuestGoal;

/// <summary>Reach a character level.</summary>
public sealed record ReachLevelGoal(ushort Level) : QuestGoal;

/// <summary>Have the given number of players show the same emotion in a waiting room.</summary>
public sealed record ShowEmotionGoal(QuestEmotion Emotion, ushort Players, ushort Times) : TimesGoal(Times);
