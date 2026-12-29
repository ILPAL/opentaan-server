using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Rooms;

namespace OpenTaan.GameServer.Matches;

/// <summary>Where a character starts a match, and which way it faces.</summary>
/// <param name="X">Across the map.</param>
/// <param name="Y">Down the map.</param>
/// <param name="FacesLeft">Whether it faces left; otherwise it faces right.</param>
public readonly record struct StartPoint(int X, int Y, bool FacesLeft);

/// <summary>The places where characters start on each map in a match between teams, and the server's draw of one for each.</summary>
/// <remarks>
/// <para>
/// The client puts each character where the start of the match says, and never looks at the
/// places its own map files list: they are for the server. They come from a file whoever runs
/// the server keeps beside it, named by <see cref="MatchOptions.StartPlacesFile"/>. Without
/// one, and on a map it does not list, every character starts at <see cref="MatchRules.CommonStart"/>.
/// </para>
/// <para>
/// A map may have places of each team's own, on its side of the map, and places for either.
/// They come in groups, each laid out for both teams by itself, so a match draws one of them
/// for everyone and goes on to another only for a character it has no place left for.
/// </para>
/// </remarks>
public sealed class StartPlaces
{
    private static readonly byte[] Teams = [1, 2];

    // The places of each map, by group.
    private readonly Dictionary<ushort, StartPlace[][]> _maps = [];

    /// <summary>The places <paramref name="maps"/> list.</summary>
    /// <exception cref="ArgumentException">There are no maps, one is listed twice, or one has no place for a team, or a place for a team there is not.</exception>
    public StartPlaces(IReadOnlyList<MapStartPlaces> maps)
    {
        ArgumentNullException.ThrowIfNull(maps);
        if (maps.Count == 0)
        {
            throw new ArgumentException("A list of start places must hold at least one map.", nameof(maps));
        }

        foreach (var (mapId, places) in maps)
        {
            if (places.FirstOrDefault(place => place.Team is { } team && !Teams.Contains(team)) is { } stray)
            {
                throw new ArgumentException($"Map {mapId} has a place for team {stray.Team}, and the teams are 1 and 2.", nameof(maps));
            }

            foreach (var team in Teams)
            {
                if (!places.Any(place => IsFor(place, team)))
                {
                    throw new ArgumentException($"Map {mapId} has no place for team {team}.", nameof(maps));
                }
            }

            if (!_maps.TryAdd(mapId, [.. places.GroupBy(place => place.Group).Select(group => group.ToArray())]))
            {
                throw new ArgumentException($"Map {mapId} is listed twice.", nameof(maps));
            }
        }
    }

    private StartPlaces()
    {
    }

    /// <summary>No map's places: every character starts at <see cref="MatchRules.CommonStart"/>.</summary>
    public static StartPlaces None { get; } = new();

    /// <summary>How many maps have places.</summary>
    public int Count => _maps.Count;

    /// <summary>
    /// Draws where each character in <paramref name="slots"/> starts a match on map
    /// <paramref name="mapId"/>: for none of them when the map has no places here.
    /// </summary>
    /// <remarks>
    /// One of the map's groups of places is drawn, and each character, in the order of
    /// <paramref name="slots"/>, takes one of the group's places at random: one of its team's
    /// own as long as there is any, then one for either team. A character the group has no
    /// place left for takes one of another group, and characters share a place only once the
    /// map has none left for them. Everyone faces the middle of the map's places.
    /// </remarks>
    public IReadOnlyDictionary<byte, StartPoint> Draw(ushort mapId, IReadOnlyList<byte> slots, Random random)
    {
        ArgumentNullException.ThrowIfNull(slots);
        ArgumentNullException.ThrowIfNull(random);

        var starts = new Dictionary<byte, StartPoint>();
        if (!_maps.TryGetValue(mapId, out var groups))
        {
            return starts;
        }

        var across = groups.SelectMany(group => group).Select(place => place.X).ToArray();
        var middle = (across.Min() + (double)across.Max()) / 2;
        var free = InTakingOrder(groups, random);
        foreach (var slot in slots)
        {
            var team = Seating.TeamOf(slot);
            var next = free.FindIndex(place => IsFor(place, team));
            if (next < 0)
            {
                free.AddRange(InTakingOrder(groups, random));
                next = free.FindIndex(place => IsFor(place, team));
            }

            var place = free[next];
            free.RemoveAt(next);
            starts.Add(slot, new StartPoint(place.X, place.Y, FacesLeft: place.X > middle));
        }

        return starts;
    }

    /// <summary>
    /// Reads the places from the file the setting names, found as <see cref="LocalFiles.Locate"/>
    /// finds a file from <paramref name="contentRoot"/>; with no file named, there are
    /// <see cref="None"/>.
    /// </summary>
    /// <param name="matches">The match settings.</param>
    /// <param name="contentRoot">Where a relative path is looked for first.</param>
    /// <param name="found">Where the file was found, or null when none is named or it was not found.</param>
    /// <param name="problem">Why there are no places, for the message the server refuses to start with.</param>
    /// <returns>The places, or null when the file named cannot be used.</returns>
    public static StartPlaces? LoadConfigured(IConfigurationSection matches, string contentRoot, out string? found, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(matches);
        const string Setting = $"{MatchOptions.Section}:{nameof(MatchOptions.StartPlacesFile)}";

        found = null;
        problem = null;
        var file = matches[nameof(MatchOptions.StartPlacesFile)];
        if (string.IsNullOrEmpty(file))
        {
            return None;
        }

        found = LocalFiles.Locate(file, contentRoot);
        if (found is null)
        {
            problem = $"{Setting} names {file}, which is not in {contentRoot} or any folder above it";
            return null;
        }

        IReadOnlyList<MapStartPlaces> maps = [];
        var refusal = ClientDataFile.TryRead(found, out var bytes) ?? StartPlacesJson.TryRead(bytes, out maps);
        StartPlaces? places = null;
        if (refusal is null)
        {
            try
            {
                places = new StartPlaces(maps);
            }
            catch (ArgumentException exception)
            {
                refusal = exception.Message;
            }
        }

        problem = refusal is null ? null : $"The start places in {found} cannot be used: {refusal}";
        return places;
    }

    private static bool IsFor(StartPlace place, byte team) => place.Team is null || place.Team == team;

    // All the map's places in the order characters take them: one group after another, and in
    // each group the teams' own, then those for either, both at random.
    private static List<StartPlace> InTakingOrder(StartPlace[][] groups, Random random)
    {
        var drawn = groups.ToArray();
        random.Shuffle(drawn);
        var order = new List<StartPlace>();
        foreach (var group in drawn)
        {
            var places = group.ToArray();
            random.Shuffle(places);
            order.AddRange(places.OrderBy(place => place.Team is null));
        }

        return order;
    }
}
