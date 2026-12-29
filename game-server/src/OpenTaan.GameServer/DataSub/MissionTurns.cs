namespace OpenTaan.GameServer.DataSub;

/// <summary>What the client's own file of a mission says of how many turns its levels allow.</summary>
/// <param name="Levels">The mission's levels, as the file orders them.</param>
/// <param name="Difficulties">What each difficulty does to them.</param>
public sealed record MissionTurns(IReadOnlyList<MissionLevelTurns> Levels, IReadOnlyList<MissionDifficultyTurns> Difficulties);

/// <summary>How many turns a level allows, before the difficulty scales them.</summary>
/// <param name="Level">The level, from 1.</param>
/// <param name="Turns">The turns it allows whoever plays it.</param>
/// <param name="TurnsForEachCharacter">The turns each character adds.</param>
public sealed record MissionLevelTurns(byte Level, ushort Turns, ushort TurnsForEachCharacter);

/// <summary>What a difficulty scales a level's turns by.</summary>
/// <param name="Difficulty">The difficulty, from 0, the easiest.</param>
/// <param name="Turns">What it scales <see cref="MissionLevelTurns.Turns"/> by.</param>
/// <param name="TurnsForEachCharacter">What it scales <see cref="MissionLevelTurns.TurnsForEachCharacter"/> by.</param>
public sealed record MissionDifficultyTurns(byte Difficulty, float Turns, float TurnsForEachCharacter);
