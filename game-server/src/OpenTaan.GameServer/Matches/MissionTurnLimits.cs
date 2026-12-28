using System.Globalization;
using Microsoft.Extensions.Configuration;
using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Rooms;

namespace OpenTaan.GameServer.Matches;

/// <summary>How many turns the levels of a mission allow, from the client's own files of the missions.</summary>
/// <remarks>
/// <para>
/// Every client works a level's turns out from its own copy of the mission, shows them, and
/// tells the server as it asks for the level. A server whose host gives it the same file
/// works them out for itself, and takes no client's word; see <see cref="MissionLevels.TurnLimit"/>.
/// The files are named by <see cref="RoomOptions.MissionFiles"/>, one for each mission, and a
/// mission without one goes by what the clients say.
/// </para>
/// <para>
/// A level has turns of its own and turns for each character that started the match, up to
/// four. The difficulty scales both, and a fraction is dropped from each before they are
/// added, so the sum is the one every client shows.
/// </para>
/// </remarks>
public sealed class MissionTurnLimits
{
    // However many more play, only so many add turns.
    private const int MostCharactersCounted = 4;

    private readonly IReadOnlyDictionary<ushort, MissionTurns> _missions;

    /// <summary>The limits <paramref name="missions"/> give, by the mission's number.</summary>
    /// <param name="missions">The turns of each mission, with its levels in order.</param>
    public MissionTurnLimits(IReadOnlyDictionary<ushort, MissionTurns> missions)
        : this(missions, new Dictionary<ushort, string>())
    {
    }

    private MissionTurnLimits(IReadOnlyDictionary<ushort, MissionTurns> missions, IReadOnlyDictionary<ushort, string> sources)
    {
        ArgumentNullException.ThrowIfNull(missions);
        _missions = missions;
        Sources = sources;
    }

    /// <summary>No mission's limits: every level allows what the clients say.</summary>
    public static MissionTurnLimits None { get; } = new(new Dictionary<ushort, MissionTurns>());

    /// <summary>The file each mission's limits were read from, by the mission's number.</summary>
    public IReadOnlyDictionary<ushort, string> Sources { get; }

    /// <summary>
    /// How many turns each level of <paramref name="mission"/> allows, in the levels' order, or
    /// null when the server has no file of the mission.
    /// </summary>
    /// <param name="mission">The mission's number.</param>
    /// <param name="difficulty">The difficulty it is played at.</param>
    /// <param name="characters">How many characters started the match.</param>
    public IReadOnlyList<uint>? Of(ushort mission, byte difficulty, int characters)
    {
        if (!_missions.TryGetValue(mission, out var turns))
        {
            return null;
        }

        var scale = turns.Difficulties.First(scaling => scaling.Difficulty == difficulty);
        return [.. turns.Levels.Select(level => (uint)LimitOf(level, scale, characters))];
    }

    /// <summary>
    /// Reads the file the settings name for each mission, found as <see cref="LocalFiles.Locate"/>
    /// finds a file from <paramref name="contentRoot"/>; with none named, there are <see cref="None"/>.
    /// </summary>
    /// <param name="rooms">The room settings, which also say how many levels each mission has.</param>
    /// <param name="contentRoot">Where a relative path is looked for first.</param>
    /// <param name="problem">Why there are no limits, for the message the server refuses to start with.</param>
    /// <returns>The limits, or null when a file named cannot be used.</returns>
    public static MissionTurnLimits? LoadConfigured(IConfigurationSection rooms, string contentRoot, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(rooms);

        problem = null;
        var playable = rooms.Get<RoomOptions>()?.Missions ?? new RoomOptions().Missions;
        var missions = new Dictionary<ushort, MissionTurns>();
        var sources = new Dictionary<ushort, string>();

        // Read one by one: binding them to the options leaves out a key that is no number, and
        // a host who names a mission otherwise would not hear that its file goes unused.
        foreach (var named in rooms.GetSection(nameof(RoomOptions.MissionFiles)).GetChildren())
        {
            if (named.Value is not { Length: > 0 } file)
            {
                continue;
            }

            var setting = $"{RoomOptions.Section}:{nameof(RoomOptions.MissionFiles)}:{named.Key}";
            if (!ushort.TryParse(named.Key, NumberStyles.None, CultureInfo.InvariantCulture, out var mission))
            {
                problem = $"{setting} names a file, and {named.Key} is not the number of a mission";
                return null;
            }

            if (!playable.TryGetValue(mission, out var levels))
            {
                problem = $"{setting} names a file, and {RoomOptions.Section}:{nameof(RoomOptions.Missions)} lists no mission {mission}";
                return null;
            }

            if (LocalFiles.Locate(file, contentRoot) is not { } found)
            {
                problem = $"{setting} names {file}, which is not in {contentRoot} or any folder above it";
                return null;
            }

            MissionTurns? turns = null;
            var refusal = ClientDataFile.TryRead(found, out var bytes) ?? MissionXml.TryRead(bytes, out turns);
            if (refusal is null)
            {
                turns = turns! with { Levels = [.. turns.Levels.OrderBy(level => level.Level)] };
                refusal = ProblemOf(turns, mission, levels);
            }

            if (refusal is not null)
            {
                problem = $"{setting} names {found}, which cannot be used: {refusal}";
                return null;
            }

            missions[mission] = turns!;
            sources[mission] = found;
        }

        return missions.Count == 0 ? None : new MissionTurnLimits(missions, sources);
    }

    // Why a mission's turns, its levels in order, cannot be used, or null when they can.
    private static string? ProblemOf(MissionTurns turns, ushort mission, byte levels)
    {
        if (!turns.Levels.Select(level => (int)level.Level).SequenceEqual(Enumerable.Range(1, turns.Levels.Count)))
        {
            return "its levels are not numbered from 1, each once";
        }

        if (turns.Levels.Count != levels)
        {
            return $"it has {turns.Levels.Count} levels, and {RoomOptions.Section}:{nameof(RoomOptions.Missions)} gives mission {mission} {levels}";
        }

        if (!turns.Difficulties.Select(scaling => (int)scaling.Difficulty).Order().SequenceEqual(Enumerable.Range(0, RoomRules.HardestDifficulty + 1)))
        {
            return "its difficulties are not easy, normal and hard, each once";
        }

        // More characters never allow fewer turns, so the fewest and the most say it for all.
        return (from level in turns.Levels
                from scaling in turns.Difficulties
                from characters in new[] { 1, MostCharactersCounted }
                let limit = LimitOf(level, scaling, characters)
                where limit is not (>= 1 and <= ushort.MaxValue)
                select $"level {level.Level} allows {limit} turns at difficulty {scaling.Difficulty}, not 1 to {ushort.MaxValue}").FirstOrDefault();
    }

    private static double LimitOf(MissionLevelTurns level, MissionDifficultyTurns scaling, int characters) =>
        Math.Floor((double)level.Turns * scaling.Turns)
        + (Math.Min(characters, MostCharactersCounted) * Math.Floor((double)level.TurnsForEachCharacter * scaling.TurnsForEachCharacter));
}
