using System.Text;
using Microsoft.Extensions.Configuration;
using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Matches;
using OpenTaan.GameServer.Rooms;

namespace OpenTaan.Tests.GameServer;

/// <summary>
/// The places characters start at in a match between teams: who may take which, the draw of
/// one for each character, and reading them from a file. Every map, place and file is
/// invented.
/// </summary>
public sealed class StartPlacesTests : IDisposable
{
    private const ushort Map = 901;

    private const string ValidFile = """
        {
          "maps": [
            {
              "mapId": 901,
              "places": [
                { "x": 120, "y": 640, "team": 1 },
                { "x": 880, "y": 655, "team": 2, "group": 0 },
                { "x": 500, "y": 610, "group": 3 }
              ]
            },
            { "mapId": 902, "places": [ { "x": 300, "y": 400 } ] }
          ]
        }
        """;

    // Slots 0, 1, 4 and 5 are the first team's, and 2, 3, 6 and 7 the second's.
    private static readonly byte[] EverySlot = [0, 1, 2, 3, 4, 5, 6, 7];

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("start-places-");

    [Fact]
    public void NobodyHasAPlaceOnAMapThatIsNotListed()
    {
        Assert.Empty(PlacesOf(new StartPlace(120, 640)).Draw(902, EverySlot, new Random(1)));
        Assert.Empty(StartPlaces.None.Draw(Map, EverySlot, new Random(1)));
        Assert.Equal(0, StartPlaces.None.Count);
    }

    [Fact]
    public void ACharacterTakesAPlaceOfItsTeamsOwnBeforeOneForEitherTeam()
    {
        var places = PlacesOf(
            new StartPlace(500, 610),
            new StartPlace(880, 655, Team: 2),
            new StartPlace(460, 620),
            new StartPlace(120, 640, Team: 1));

        // The first of each kind: slots 0 and 2 have a place of their team's, and slots 1 and
        // 3 are left with those for either.
        Assert.Equal(
            [(0, 120), (1, 500), (2, 880), (3, 460)],
            StartsIn(places.Draw(Map, [0, 1, 2, 3], new ScriptedChance(seed: 0))));
    }

    [Fact]
    public void AMatchStartsEveryoneInOneGroupOfPlacesAndWhichIsDrawn()
    {
        var places = PlacesOf(
            new StartPlace(100, 600, Team: 1),
            new StartPlace(900, 600, Team: 2),
            new StartPlace(200, 600, Team: 1, Group: 1),
            new StartPlace(800, 600, Team: 2, Group: 1),
            new StartPlace(300, 600, Team: 1, Group: 2),
            new StartPlace(700, 600, Team: 2, Group: 2));
        var chance = new ScriptedChance(seed: 0);

        chance.Draws.Enqueue(1);
        Assert.Equal([(0, 200), (2, 800)], StartsIn(places.Draw(Map, [0, 2], chance)));
        chance.Draws.Enqueue(2);
        Assert.Equal([(0, 300), (2, 700)], StartsIn(places.Draw(Map, [0, 2], chance)));
        Assert.Equal([(0, 100), (2, 900)], StartsIn(places.Draw(Map, [0, 2], chance)));
        Assert.Equal(3, chance.DrawnAmong[0]);
    }

    [Fact]
    public void ACharacterItsGroupHasNoPlaceForStartsInAnotherGroup()
    {
        var places = PlacesOf(
            new StartPlace(100, 600, Team: 1),
            new StartPlace(500, 600),
            new StartPlace(900, 600, Team: 2),
            new StartPlace(200, 600, Team: 1, Group: 1),
            new StartPlace(800, 600, Team: 2, Group: 1));

        // A place for either team in the group drawn comes before a team's own in another.
        Assert.Equal(
            [(0, 100), (1, 500), (2, 900), (3, 800), (4, 200)],
            StartsIn(places.Draw(Map, [0, 1, 2, 3, 4], new ScriptedChance(seed: 0))));
    }

    [Fact]
    public void CharactersShareAPlaceOnlyOnceTheMapHasNoneLeft()
    {
        var places = PlacesOf(new StartPlace(100, 600, Team: 1), new StartPlace(500, 600), new StartPlace(900, 600, Team: 2));

        for (var seed = 0; seed < 50; seed++)
        {
            var random = new Random(seed);
            Assert.Equal(3, places.Draw(Map, [0, 1, 2], random).Values.Distinct().Count());

            var full = places.Draw(Map, EverySlot, random);
            Assert.Equal(EverySlot, full.Keys.Order());
            Assert.All(full, start => Assert.NotEqual(Seating.TeamOf(start.Key) == 1 ? 900 : 100, start.Value.X));
        }
    }

    [Fact]
    public void EveryPlaceATeamMayTakeIsDrawnForItAndNoOther()
    {
        var places = PlacesOf(
            new StartPlace(100, 600, Team: 1),
            new StartPlace(200, 600, Team: 1),
            new StartPlace(500, 600, Group: 1),
            new StartPlace(520, 600, Group: 1),
            new StartPlace(900, 600, Team: 2));
        var random = new Random(1);
        var drawn = Enumerable.Range(0, 400).SelectMany(_ => places.Draw(Map, [0, 2], random)).ToLookup(start => start.Key, start => start.Value.X);

        Assert.Equal([100, 200, 500, 520], drawn[0].Distinct().Order());
        Assert.Equal([500, 520, 900], drawn[2].Distinct().Order());
    }

    [Fact]
    public void EveryoneFacesTheMiddleOfTheMapsPlaces()
    {
        // The middle is halfway between the outermost places, 100 and 1000, whichever group
        // they are in and wherever the others are.
        var places = PlacesOf(
            new StartPlace(100, 600),
            new StartPlace(140, 610),
            new StartPlace(550, 620),
            new StartPlace(551, 630),
            new StartPlace(1000, 640, Group: 1));

        var starts = places.Draw(Map, [0, 1, 2, 3, 4], new ScriptedChance(seed: 0));

        Assert.Equal(
            [new StartPoint(100, 600, false), new StartPoint(140, 610, false), new StartPoint(550, 620, false), new StartPoint(551, 630, true), new StartPoint(1000, 640, true)],
            starts.OrderBy(start => start.Key).Select(start => start.Value));
        Assert.False(PlacesOf(new StartPlace(300, 400)).Draw(Map, [0], new Random(1))[0].FacesLeft);
    }

    [Fact]
    public void WithoutTheSettingThereAreNoPlaces()
    {
        Assert.Same(StartPlaces.None, StartPlaces.LoadConfigured(MatchesWith(null), _root.FullName, out var found, out var problem));
        Assert.Equal((null, null), (found, problem));
        Assert.Same(StartPlaces.None, StartPlaces.LoadConfigured(MatchesWith(string.Empty), _root.FullName, out _, out _));
    }

    [Fact]
    public void AFileIsReadFromAFolderAboveTheContentRootAndAPlaceMayLeaveOutItsTeamAndItsGroup()
    {
        // As when the server is started from its build output rather than its project.
        var contentRoot = _root.CreateSubdirectory(Path.Combine("src", "bin", "Debug"));
        var data = _root.CreateSubdirectory("client-data");
        File.WriteAllText(Path.Combine(data.FullName, "start-places.json"), ValidFile);

        var places = StartPlaces.LoadConfigured(MatchesWith("client-data/start-places.json"), contentRoot.FullName, out var found, out var problem);

        Assert.Null(problem);
        Assert.Equal(Path.Combine(data.FullName, "start-places.json"), found);
        Assert.Equal(2, places!.Count);

        // The place for either is in a group of its own, so it is taken last.
        var starts = places.Draw(Map, [0, 1, 2], new ScriptedChance(seed: 0));
        Assert.Equal((new StartPoint(120, 640, false), new StartPoint(500, 610, false), new StartPoint(880, 655, true)), (starts[0], starts[1], starts[2]));
    }

    [Fact]
    public void AFileNotThereIsRefusedNamingItAndWhereItWasLookedFor()
    {
        Assert.Null(StartPlaces.LoadConfigured(MatchesWith("missing.json"), _root.FullName, out var found, out var problem));
        Assert.Null(found);
        Assert.StartsWith("Matches:StartPlacesFile names missing.json", problem, StringComparison.Ordinal);
        Assert.Contains(_root.FullName, problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("not json", "invalid")]
    [InlineData("null", "null")]
    [InlineData("""{ "maps": [] }""", "at least one map")]
    [InlineData("""{ "maps": [ null ] }""", "A map is null")]
    [InlineData("""{ "maps": [ { "mapId": 901, "places": [ null ] } ] }""", "A place of map 901 is null")]
    [InlineData("""{ "maps": [ { "mapId": 901, "places": [] } ] }""", "Map 901 has no place for team 1")]
    [InlineData("""{ "maps": [ { "mapId": 901, "places": [ { "x": 1, "y": 2, "team": 1 } ] } ] }""", "Map 901 has no place for team 2")]
    [InlineData("""{ "maps": [ { "mapId": 901, "places": [ { "x": 1, "y": 2 }, { "x": 1, "y": 2, "team": 3 } ] } ] }""", "Map 901 has a place for team 3")]
    [InlineData("""{ "maps": [ { "mapId": 901, "places": [ { "x": 1, "y": 2 }, { "x": 1, "y": 2, "team": 0 } ] } ] }""", "Map 901 has a place for team 0")]
    [InlineData("""{ "maps": [ { "mapId": 901, "places": [ { "x": 1, "y": 2 } ] }, { "mapId": 901, "places": [ { "x": 3, "y": 4 } ] } ] }""", "Map 901 is listed twice")]
    [InlineData("""{ "maps": [ { "mapId": 901, "places": [ { "x": 1 } ] } ] }""", "'y'")]
    [InlineData("""{ "maps": [ { "mapId": 901, "places": [ { "x": 1, "y": 2, "side": 1 } ] } ] }""", "'side'")]
    [InlineData("""{ "places": [] }""", "'places'")]
    public void AFileThatIsNoListOfPlacesIsRefusedNamingItAndSayingWhy(string contents, string why)
    {
        var path = Path.Combine(_root.FullName, "start-places.json");
        File.WriteAllText(path, contents);

        Assert.Null(StartPlaces.LoadConfigured(MatchesWith("start-places.json"), _root.FullName, out _, out var problem));
        Assert.StartsWith($"The start places in {path} cannot be used: ", problem, StringComparison.Ordinal);
        Assert.Contains(why, problem, StringComparison.Ordinal);
    }

    public void Dispose() => _root.Delete(recursive: true);

    private static StartPlaces PlacesOf(params StartPlace[] places) => new([new MapStartPlaces(Map, places)]);

    private static IEnumerable<(int Slot, int X)> StartsIn(IReadOnlyDictionary<byte, StartPoint> starts) =>
        starts.OrderBy(start => start.Key).Select(start => ((int)start.Key, start.Value.X));

    private static IConfigurationSection MatchesWith(string? file)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(file is null
            ? """{ "Matches": { "TurnAmmo": 10 } }"""
            : $$"""{ "Matches": { "StartPlacesFile": "{{file}}" } }"""));
        return new ConfigurationBuilder().AddJsonStream(stream).Build().GetSection(MatchOptions.Section);
    }
}
