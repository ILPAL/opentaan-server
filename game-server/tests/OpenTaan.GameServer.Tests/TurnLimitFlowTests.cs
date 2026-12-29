using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Matches;
using OpenTaan.GameServer.Rooms;
using OpenTaan.Protocol.GamePlay;
using OpenTaan.Protocol.Matches;
using OpenTaan.Protocol.Results;
using OpenTaan.Protocol.Rooms;
using static OpenTaan.Tests.GameServer.Matching;
using static OpenTaan.Tests.GameServer.Playing;

namespace OpenTaan.Tests.GameServer;

/// <summary>
/// A mission lost because a level ran out of turns, and what keeps it from being lost, through
/// real sessions on loopback sockets. Every value is invented.
/// </summary>
/// <remarks>
/// Each test checks what every player was sent, packet by packet, and that nothing more is on
/// its way. The host plays slot 0 and has the first turn, the guest plays slot 1, and every
/// test runs on a clock that moves only when the test moves it.
/// </remarks>
public sealed class TurnLimitFlowTests
{
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(1);

    [Fact]
    public async Task AMissionIsLostOnceEveryClientHasPlayedTheShotOfItsLevelsLastTurn()
    {
        var services = Services(time: new ManualTime());
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await AtFirstTurnAsync(turnLimit: 2, host, guest);
        await ShotAsync(host, 0, guest);
        await FinishedAsync(0, host, guest);
        await TurnPassedAfterEnemiesAsync(0, 1, turnCount: 1, host, guest);

        await ShotAsync(guest, 1, host);
        await FinishedAsync(1, host);
        await QuietAsync(host, guest);
        await FinishedAsync(1, guest);

        // The end alone, and a lost mission's pay: the enemies take no turn after the last one.
        await EndMissionToldAsync(MatchRules.MissionsTeam,
            [new SeatOf(host, 0, Damage: 0x0506, HitRate: 1f), new SeatOf(guest, 1, Damage: 0x0506, HitRate: 1f)], host, guest);
        await QuietAsync(host, guest);
    }

    [Fact]
    public async Task AShotOfTheLastTurnThatClearsItsLevelBeginsTheNextWithTurnsOfItsOwn()
    {
        var services = Services(time: new ManualTime());
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await AtFirstTurnAsync(turnLimit: 2, host, guest);
        await ShotAsync(host, 0, guest);
        await FinishedAsync(0, host, guest);
        await TurnPassedAfterEnemiesAsync(0, 1, turnCount: 1, host, guest);

        // The next level allows no more turns than this one has had by now.
        await ShotAsync(guest, 1, host);
        foreach (var player in new[] { host, guest })
        {
            await player.SendAsync(Asking(2, turnLimit: 2));
            await FinishedAsync(1, player);
        }

        await EveryoneToldAsync(new PcGameSessionStartMissionLevel(2), PcGameSessionStartMissionLevel.TryRead, host, guest);
        await FirstTurnAsync(2, 0, host, guest);

        // It has both of them all the same.
        await ShotAsync(host, 0, guest);
        await FinishedAsync(0, host, guest);
        await TurnPassedAfterEnemiesAsync(0, 1, turnCount: 1, host, guest);
        await ShotAsync(guest, 1, host);
        await FinishedAsync(1, host, guest);
        await EndMissionToldAsync(MatchRules.MissionsTeam,
            [new SeatOf(host, 0, Damage: 2 * 0x0506, HitRate: 1f), new SeatOf(guest, 1, Damage: 2 * 0x0506, HitRate: 1f)], host, guest);
        await QuietAsync(host, guest);
    }

    [Fact]
    public async Task AShotOfTheLastTurnThatClearsTheMissionWinsIt()
    {
        // A mission of one level, so its one turn can clear it.
        var rooms = SessionHarness.ShippedRoomOptions();
        rooms.Missions = new Dictionary<ushort, byte> { [0] = 1 };
        var services = Services(rooms: rooms, time: new ManualTime());
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await AtFirstTurnAsync(turnLimit: 1, host, guest);

        await LevelClearedByShotAsync(host, 0, PqGameSessionStartMissionLevel.NoNextLevel, host, guest);

        await EndMissionToldAsync(MatchRules.PlayersTeam,
            [new SeatOf(host, 0, Damage: 0x0506, HitRate: 1f), new SeatOf(guest, 1)], host, guest);
        await QuietAsync(host, guest);
    }

    [Fact]
    public async Task APassUsesUpNoTurnOfTheLevelWhoeverPasses()
    {
        var clock = new ManualTime();
        var services = Services(time: clock);
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await AtFirstTurnAsync(turnLimit: 1, host, guest);

        // The host passes, and the server passes for the other player.
        await host.SendAsync(new PcGamePlayPassTurn(0, 0, 0, 0, 0));
        Assert.NotNull(await guest.ReceiveAsync<PcGamePlayPassTurn>(PcGamePlayPassTurn.TryRead));
        await TurnPassedAsync(0, 1, host, guest);
        clock.Advance(SessionHarness.ShippedMatchOptions().TurnWait);
        await TurnPassedAsync(1, 0, host, guest);
        await QuietAsync(host, guest);

        await ShotAsync(host, 0, guest);
        await FinishedAsync(0, host, guest);
        await EndMissionToldAsync(MatchRules.MissionsTeam,
            [new SeatOf(host, 0, Damage: 0x0506, HitRate: 1f), new SeatOf(guest, 1)], host, guest);
        await QuietAsync(host, guest);
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(PqGameSessionStartMissionLevel.NoValue)]
    public async Task ALevelWhoseRequestGivesNoLimitNeverRunsOutOfTurns(uint turnLimit)
    {
        var services = Services(time: new ManualTime());
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await AtFirstTurnAsync(turnLimit, host, guest);

        await ShotAsync(host, 0, guest);
        await FinishedAsync(0, host, guest);
        await TurnPassedAfterEnemiesAsync(0, 1, turnCount: 1, host, guest);
        await ShotAsync(guest, 1, host);
        await FinishedAsync(1, host, guest);
        await TurnPassedAfterEnemiesAsync(1, 0, turnCount: 2, host, guest);
        await QuietAsync(host, guest);
    }

    [Fact]
    public async Task ALastTurnsShotNoClientReportsPlayedBackLosesTheMissionOnceTheLongestShotIsOver()
    {
        var clock = new ManualTime();
        var services = Services(time: clock);
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await AtFirstTurnAsync(turnLimit: 1, host, guest);
        await ShotAsync(host, 0, guest);

        clock.Advance(SessionHarness.ShippedMatchOptions().LongestShot - Tick);
        await QuietAsync(host, guest);
        clock.Advance(Tick);

        await EndMissionToldAsync(MatchRules.MissionsTeam,
            [new SeatOf(host, 0, Damage: 0x0506, HitRate: 1f), new SeatOf(guest, 1)], host, guest);
        await QuietAsync(host, guest);
    }

    [Fact]
    public async Task ALastTurnsShotIsStillWaitedForWhenAnotherPlayerGivesUpDuringIt()
    {
        var services = Services(time: new ManualTime());
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await AtFirstTurnAsync(turnLimit: 1, host, guest);
        await ShotAsync(host, 0, guest);

        // The clear may still come, so nothing is decided before the shot is played back.
        await guest.SendAsync(new PcGamePlayGiveUp());
        await QuietAsync(host, guest);

        await FinishedAsync(0, host, guest);
        await EndMissionToldAsync(MatchRules.MissionsTeam,
            [new SeatOf(host, 0, Damage: 0x0506, HitRate: 1f), new SeatOf(guest, 1, GaveUp: true)], host, guest);
        await QuietAsync(host, guest);
    }

    [Fact]
    public async Task WithTheMissionsOwnFileItsNumberOfTurnsCountsAndNotTheClients()
    {
        // Two turns for two characters at the easiest difficulty, whatever the clients say.
        var services = Services(time: new ManualTime(), missionTurns: TurnsOf(mission: 0, turns: 0, forEachCharacter: 1));
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await AtFirstTurnAsync(turnLimit: 1, host, guest);

        await ShotAsync(host, 0, guest);
        await FinishedAsync(0, host, guest);
        await TurnPassedAfterEnemiesAsync(0, 1, turnCount: 1, host, guest);
        await ShotAsync(guest, 1, host);
        await FinishedAsync(1, host, guest);

        await EndMissionToldAsync(MatchRules.MissionsTeam,
            [new SeatOf(host, 0, Damage: 0x0506, HitRate: 1f), new SeatOf(guest, 1, Damage: 0x0506, HitRate: 1f)], host, guest);
        await QuietAsync(host, guest);
    }

    [Fact]
    public async Task EveryCharacterThatStartedAddsItsTurnsTwoOfOneConnectionIncluded()
    {
        var services = Services(time: new ManualTime(), missionTurns: TurnsOf(mission: 0, turns: 0, forEachCharacter: 1));
        await using var pair = await ArriveAsync(services, ChannelId, "Kimi", "Hoang");
        await MissionRoomAsync(pair);
        await StartedAsync(pair, pair);
        await LevelBegunAsync(1, pair);
        await FirstTurnAsync(1, 0, pair);

        await ShotAsync(pair, 0);
        await FinishedAsync(0, pair);
        await TurnPassedAfterEnemiesAsync(0, 1, turnCount: 1, pair);
        await ShotAsync(pair, 1);
        await FinishedAsync(1, pair);

        await EndMissionToldAsync(MatchRules.MissionsTeam,
            [new SeatOf(pair, 0, Damage: 0x0506, HitRate: 1f), new SeatOf(pair, 1, Position: 1, Damage: 0x0506, HitRate: 1f)], pair);
        await QuietAsync(pair);
    }

    [Fact]
    public async Task TheRoomsDifficultyScalesTheFilesNumberOfTurns()
    {
        // Three turns at the easiest difficulty, and one at the hardest.
        var services = Services(time: new ManualTime(), missionTurns: TurnsOf(mission: 0, turns: 3, forEachCharacter: 0));
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await MissionRoomAsync(host);
        await host.SendAsync(new PqGameSessionChangeGameOption(0, GameMode.Items, ChanceMode.Bonus, RoomRules.HardestDifficulty));
        Assert.NotNull(await host.ReceiveAsync<PcGameSessionChangeGameOption>(PcGameSessionChangeGameOption.TryRead));
        await StartedAsync(host, host);
        await LevelBegunAsync(1, host);
        await FirstTurnAsync(1, 0, host);

        await ShotAsync(host, 0);
        await FinishedAsync(0, host);

        Assert.NotNull(await host.ReceiveAsync<PcResultSetReward>(PcResultSetReward.TryRead));
        var end = await host.ReceiveAsync<PcGameSessionEndGame>(PcGameSessionEndGame.TryRead);
        Assert.Equal(MatchRules.MissionsTeam, end.Result.WinningTeam);
    }

    [Fact]
    public async Task AMissionWithNoFileOfItsOwnStillTakesTheClientsNumberOfTurns()
    {
        var services = Services(time: new ManualTime(), missionTurns: TurnsOf(mission: 1, turns: 40, forEachCharacter: 0));
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await AtFirstTurnAsync(turnLimit: 1, host, guest);

        await ShotAsync(host, 0, guest);
        await FinishedAsync(0, host, guest);

        await EndMissionToldAsync(MatchRules.MissionsTeam,
            [new SeatOf(host, 0, Damage: 0x0506, HitRate: 1f), new SeatOf(guest, 1)], host, guest);
        await QuietAsync(host, guest);
    }

    // The turns of a mission whose levels all allow the same, and of those a third at the hardest difficulty.
    private static MissionTurnLimits TurnsOf(ushort mission, ushort turns, ushort forEachCharacter) => new(new Dictionary<ushort, MissionTurns>
    {
        [mission] = new(
            [.. Enumerable.Range(1, SessionHarness.ShippedRoomOptions().Missions[mission]).Select(level => new MissionLevelTurns((byte)level, turns, forEachCharacter))],
            [new MissionDifficultyTurns(0, 1f, 1f), new MissionDifficultyTurns(1, 1f, 1f), new MissionDifficultyTurns(2, 0.34f, 1f)]),
    });

    // A mission started by the host with one other player, at its first level's first turn, of turnLimit.
    private static async Task AtFirstTurnAsync(uint turnLimit, Player host, Player guest)
    {
        await MissionRoomAsync(host, guest);
        await StartedAsync(host, host, guest);
        await host.SendAsync(Asking(1, turnLimit));
        await guest.SendAsync(Asking(1, turnLimit));
        await EveryoneToldAsync(new PcGameSessionStartMissionLevel(1), PcGameSessionStartMissionLevel.TryRead, host, guest);
        await FirstTurnAsync(1, 0, host, guest);
    }
}
