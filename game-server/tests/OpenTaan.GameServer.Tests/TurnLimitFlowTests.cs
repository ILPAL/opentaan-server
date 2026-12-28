using OpenTaan.GameServer.Matches;
using OpenTaan.Protocol.GamePlay;
using OpenTaan.Protocol.Matches;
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
