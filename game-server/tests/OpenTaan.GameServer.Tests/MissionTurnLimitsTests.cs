using System.Text;
using Microsoft.Extensions.Configuration;
using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Matches;
using OpenTaan.GameServer.Rooms;

namespace OpenTaan.Tests.GameServer;

/// <summary>
/// The turns a mission's levels allow, read from the client's own file of the mission and
/// worked out as the client does. Every value is invented.
/// </summary>
public sealed class MissionTurnLimitsTests : IDisposable
{
    // Laid out as the client's own files are, with what this server does not use.
    private const string TwoLevels = """
        <?xml version="1.0" encoding="UTF-16" ?>
        <mission>
         <common>
          <title>Cánh đồng</title>
          <mapid>901</mapid>
         </common>
         <!-- An enemy, whose own turn is not a level's -->
         <enemy><id>0</id><hp>100</hp><move><turn min="-3" max="3" /></move></enemy>
         <level>
          <index>1</index>
          <baseturn>35</baseturn>
          <playerturn>5</playerturn>
          <end type="enemyKill" param="3" />
          <needEnemyTurn>true</needEnemyTurn>
          <enemy><id>0</id><turn>0</turn><count>3</count></enemy>
          <say><say cond="turn" max="1" rat="5" msg="$" /></say>
         </level>
         <level>
          <index>2</index>
          <baseturn> 9 </baseturn>
          <playerturn>2</playerturn>
         </level>
         <difficulty><grade>easy</grade><baseturn>1.0</baseturn><playerturn>1.0</playerturn><moveMin>0.8</moveMin></difficulty>
         <difficulty><grade>normal</grade><baseturn>0.9</baseturn><playerturn>0.7</playerturn></difficulty>
         <difficulty><grade>hard</grade><baseturn>0.5</baseturn><playerturn>0.4</playerturn></difficulty>
        </mission>
        """;

    private const string Level = "<level><index>1</index><baseturn>10</baseturn><playerturn>2</playerturn></level>";

    private const string Difficulties =
        "<difficulty><grade>easy</grade><baseturn>1</baseturn><playerturn>1</playerturn></difficulty>" +
        "<difficulty><grade>normal</grade><baseturn>1</baseturn><playerturn>1</playerturn></difficulty>" +
        "<difficulty><grade>hard</grade><baseturn>1</baseturn><playerturn>1</playerturn></difficulty>";

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("mission-turns-");

    [Theory]
    [InlineData(0, 1, 40, 11)]
    [InlineData(0, 2, 45, 13)]
    [InlineData(1, 1, 34, 9)] // 35 x 0.9 and 5 x 0.7 are 31.5 and 3.5, and each loses its half by itself.
    [InlineData(1, 4, 43, 12)]
    [InlineData(2, 1, 19, 4)]
    [InlineData(2, 3, 23, 4)]
    public void ALevelsTurnsAndThoseForEachCharacterAreScaledByTheDifficultyAndRoundedDownEachByItself(
        byte difficulty, int characters, uint first, uint second)
    {
        var limits = Loaded(TwoLevels, levels: 2);

        Assert.Equal([first, second], limits.Of(7, difficulty, characters)!);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(8)]
    public void NoMoreThanFourCharactersAddTurns(int characters)
    {
        var limits = Loaded(TwoLevels, levels: 2);

        Assert.Equal([55u, 17u], limits.Of(7, 0, characters)!);
    }

    [Fact]
    public void LevelsMayBeInAnyOrder()
    {
        var limits = Loaded(
            "<mission>" + Level.Replace("<index>1<", "<index>2<", StringComparison.Ordinal) +
            "<level><index>1</index><baseturn>20</baseturn><playerturn>0</playerturn></level>" + Difficulties + "</mission>",
            levels: 2);

        Assert.Equal([20u, 12u], limits.Of(7, 0, 1)!);
    }

    [Fact]
    public void AMissionWithNoFileHasNoLimitsHere()
    {
        Assert.Null(Loaded(TwoLevels, levels: 2).Of(6, 0, 1));
        Assert.Null(MissionTurnLimits.None.Of(7, 0, 1));
    }

    [Fact]
    public void WithoutTheSettingNoMissionHasAFile()
    {
        Assert.Same(MissionTurnLimits.None, MissionTurnLimits.LoadConfigured(RoomsWith("""{ "7": 2 }""", "{}"), _root.FullName, out var problem));
        Assert.Null(problem);

        // Empty, as an environment variable turns a setting off.
        Assert.Same(MissionTurnLimits.None, MissionTurnLimits.LoadConfigured(RoomsWith("""{ "7": 2 }""", """{ "7": "" }"""), _root.FullName, out problem));
        Assert.Null(problem);
        Assert.Empty(MissionTurnLimits.None.Sources);
    }

    [Fact]
    public void EachMissionsFileIsReadFromAFolderAboveTheContentRoot()
    {
        // As when the server is started from its build output rather than its project.
        var contentRoot = _root.CreateSubdirectory(Path.Combine("src", "bin", "Debug"));
        var first = Written(TwoLevels, "first.xml");
        var second = Written("<mission>" + Level + Difficulties + "</mission>", "second.xml");

        var limits = MissionTurnLimits.LoadConfigured(
            RoomsWith("""{ "7": 2, "8": 1, "9": 3 }""", """{ "8": "client-data/second.xml", "7": "client-data/first.xml" }"""),
            contentRoot.FullName,
            out var problem);

        Assert.Null(problem);
        Assert.Equal([(7, first), (8, second)], limits!.Sources.OrderBy(source => source.Key).Select(source => ((int)source.Key, source.Value)));
        Assert.Equal([40u, 11u], limits.Of(7, 0, 1)!);
        Assert.Equal([12u], limits.Of(8, 0, 1)!);
        Assert.Null(limits.Of(9, 0, 1));
    }

    [Fact]
    public void AFileNotThereIsRefusedNamingItAndWhereItWasLookedFor()
    {
        Assert.Null(MissionTurnLimits.LoadConfigured(RoomsWith("""{ "7": 2 }""", """{ "7": "missing.xml" }"""), _root.FullName, out var problem));
        Assert.StartsWith("Rooms:MissionFiles:7 names missing.xml", problem, StringComparison.Ordinal);
        Assert.Contains(_root.FullName, problem, StringComparison.Ordinal);
    }

    [Fact]
    public void AFileForAMissionNoRoomMayPlayIsRefused()
    {
        Written(TwoLevels, "mission.xml");

        Assert.Null(MissionTurnLimits.LoadConfigured(RoomsWith("""{ "0": 2 }""", """{ "7": "client-data/mission.xml" }"""), _root.FullName, out var problem));
        Assert.Equal("Rooms:MissionFiles:7 names a file, and Rooms:Missions lists no mission 7", problem);
    }

    [Theory]
    [InlineData("field")]
    [InlineData("-1")]
    [InlineData("70000")]
    public void AFileNamedForAnythingButAMissionsNumberIsRefused(string key)
    {
        Written(TwoLevels, "mission.xml");

        Assert.Null(MissionTurnLimits.LoadConfigured(RoomsWith("""{ "7": 2 }""", $$"""{ "{{key}}": "client-data/mission.xml" }"""), _root.FullName, out var problem));
        Assert.Equal($"Rooms:MissionFiles:{key} names a file, and {key} is not the number of a mission", problem);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void AFileOfAnotherNumberOfLevelsThanTheMissionHasIsRefused(byte levels)
    {
        // As when two missions' files are given to each other.
        Assert.Contains($"it has 2 levels, and Rooms:Missions gives mission 7 {levels}", Refused(TwoLevels, levels), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("not xml", "not well-formed XML")]
    [InlineData("""<!DOCTYPE mission [<!ENTITY a "a">]><mission />""", "not well-formed XML")]
    [InlineData("<list />", "the root is list, not mission")]
    [InlineData("<mission><level><index>1</index><baseturn>10</baseturn></level>" + Difficulties + "</mission>", "level has no playerturn")]
    [InlineData("<mission><level><index>1</index><index>1</index><baseturn>10</baseturn><playerturn>2</playerturn></level>" + Difficulties + "</mission>", "level has more than one index")]
    [InlineData("<mission><level><index>1</index><baseturn>ten</baseturn><playerturn>2</playerturn></level>" + Difficulties + "</mission>", "level's baseturn is ten")]
    [InlineData("<mission><level><index>1</index><baseturn>-10</baseturn><playerturn>2</playerturn></level>" + Difficulties + "</mission>", "level's baseturn is -10")]
    [InlineData("<mission><level><index>2</index><baseturn>10</baseturn><playerturn>2</playerturn></level>" + Difficulties + "</mission>", "levels are not numbered from 1")]
    [InlineData("<mission><level><index>1</index><baseturn>0</baseturn><playerturn>0</playerturn></level>" + Difficulties + "</mission>", "level 1 allows 0 turns at difficulty 0")]
    [InlineData("<mission><level><index>1</index><baseturn>65535</baseturn><playerturn>1</playerturn></level>" + Difficulties + "</mission>", "level 1 allows 65536 turns at difficulty 0")]
    [InlineData("<mission>" + Level + "</mission>", "difficulties are not easy, normal and hard")]
    [InlineData("<mission>" + Level + Difficulties + "<difficulty><grade>hard</grade><baseturn>1</baseturn><playerturn>1</playerturn></difficulty></mission>", "difficulties are not easy, normal and hard")]
    [InlineData("<mission>" + Level + "<difficulty><grade>brutal</grade><baseturn>1</baseturn><playerturn>1</playerturn></difficulty></mission>", "difficulty's grade is brutal")]
    [InlineData("<mission>" + Level + "<difficulty><grade>easy</grade><baseturn>half</baseturn><playerturn>1</playerturn></difficulty></mission>", "difficulty's baseturn is half")]
    public void AFileThatIsNoMissionTheServerCanUseIsRefusedNamingItAndSayingWhy(string contents, string why) =>
        Assert.Contains(why, Refused(contents, levels: 1), StringComparison.Ordinal);

    [Theory]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    public void ADifficultyThatScalesByNoNumberIsRefused(string factor) =>
        Assert.Contains(
            "level 1 allows",
            Refused("<mission>" + Level + Difficulties.Replace("easy</grade><baseturn>1<", $"easy</grade><baseturn>{factor}<", StringComparison.Ordinal) + "</mission>", levels: 1),
            StringComparison.Ordinal);

    [Fact]
    public void AFileInUtf8IsReadToo()
    {
        var bytes = Encoding.UTF8.GetBytes("""<?xml version="1.0" encoding="UTF-8"?>""" + "<mission>" + Level + Difficulties + "</mission>");

        Assert.Null(MissionXml.TryRead(bytes, out var turns));
        Assert.Equal(new MissionLevelTurns(1, 10, 2), Assert.Single(turns!.Levels));
        Assert.Equal([0, 1, 2], turns.Difficulties.Select(difficulty => (int)difficulty.Difficulty));
    }

    public void Dispose() => _root.Delete(recursive: true);

    private MissionTurnLimits Loaded(string contents, byte levels)
    {
        Written(contents, "mission.xml");
        var limits = MissionTurnLimits.LoadConfigured(RoomsWith($$"""{ "7": {{levels}} }""", """{ "7": "client-data/mission.xml" }"""), _root.FullName, out var problem);
        Assert.Null(problem);
        return limits!;
    }

    private string Refused(string contents, byte levels)
    {
        var path = Written(contents, "mission.xml");
        Assert.Null(MissionTurnLimits.LoadConfigured(RoomsWith($$"""{ "7": {{levels}} }""", """{ "7": "client-data/mission.xml" }"""), _root.FullName, out var problem));
        Assert.StartsWith($"Rooms:MissionFiles:7 names {path}, which cannot be used: ", problem, StringComparison.Ordinal);
        return problem!;
    }

    // In UTF-16 with a byte order mark, as the client's own files are.
    private string Written(string contents, string name)
    {
        var path = Path.Combine(_root.CreateSubdirectory("client-data").FullName, name);
        File.WriteAllText(path, contents, Encoding.Unicode);
        return path;
    }

    private static IConfigurationSection RoomsWith(string missions, string files)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes($$"""{ "Rooms": { "Missions": {{missions}}, "MissionFiles": {{files}} } }"""));
        return new ConfigurationBuilder().AddJsonStream(stream).Build().GetSection(RoomOptions.Section);
    }
}
