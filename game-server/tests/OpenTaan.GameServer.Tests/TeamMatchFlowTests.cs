using Microsoft.Extensions.Configuration;
using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Matches;
using OpenTaan.Protocol.GamePlay;
using OpenTaan.Protocol.Lobby;
using OpenTaan.Protocol.Matches;
using OpenTaan.Protocol.Rooms;
using static OpenTaan.Tests.GameServer.Matching;
using static OpenTaan.Tests.GameServer.Playing;

namespace OpenTaan.Tests.GameServer;

/// <summary>
/// A match between teams, from its host's start to its end: who may start one, the map it
/// is played on, the clients loading it, the teams taking turns, and a team losing once it
/// has nobody left in play, through real sessions on loopback sockets. Every value is
/// invented.
/// </summary>
/// <remarks>
/// Each test checks what every player was sent, packet by packet, and that nothing more is
/// on its way. A request the match's rules do not allow is dropped, so for one of those,
/// that nothing is sent is what is checked. Two players play one against one: the host in
/// slot 0, on the first team, and the guest in slot 2, on the second. Four play two against
/// two: the host in slot 0, then the next three in slots 2, 1 and 3, as the room seats each
/// on the team with fewer characters. A test of a wait runs on a clock that moves only when
/// the test moves it.
/// </remarks>
public sealed class TeamMatchFlowTests
{
    private const uint Seed = 0x5EED5EED;

    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(1);

    [Fact]
    public async Task AHostStartsAMatchBetweenTeamsOfTheSameSizeAndEveryoneIsToldHowEachCharacterStarts()
    {
        var services = Services(random: new ScriptedChance(Seed));
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await TeamRoomAsync(host, guest);

        var start = await StartedAsync(host, host, guest);

        // The map every new room of teams has, one entry for each character on either team,
        // the reference sessions' starting values, no captain, and no seed: only a mission
        // has one.
        Assert.Equal(
            new PcGameSessionStartGame(
                MapId: 1,
                Players:
                [
                    new GameSlotPlayInfo(0, 200, 982, false, 1000, 1000, 0, 0, 100, 0, 0),
                    new GameSlotPlayInfo(2, 200, 982, false, 1000, 1000, 0, 0, 100, 0, 0),
                ],
                Wind: 0,
                Field24: 0,
                CaptainSlots: [0xFF, 0xFF, 0xFF],
                MissionSeed: 0),
            start);
        await QuietAsync(host, guest);
    }

    [Fact]
    public async Task EachCharacterStartsAtAPlaceOfTheMapsOwnFacingTheMiddleOfTheMap()
    {
        var places = new StartPlaces(
        [
            new MapStartPlaces(1, [new StartPlace(880, 655, Team: 2), new StartPlace(500, 610), new StartPlace(120, 640, Team: 1)]),
            new MapStartPlaces(7, [new StartPlace(333, 444)]),
        ]);
        var services = Services(random: new ScriptedChance(Seed), startPlaces: places);
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await TeamRoomAsync(host, guest);

        var start = await StartedAsync(host, host, guest);

        Assert.Equal(1, start.MapId);
        Assert.Equal([(0, 120, 640, false), (2, 880, 655, true)], start.Players.Select(player => ((int)player.SlotIndex, player.X, player.Y, player.FacesLeft)));
        await QuietAsync(host, guest);
    }

    [Fact]
    public async Task ACharacterThatDiesBeforeItsClientSaysWhereItStandsIsAGhostWhereItStarted()
    {
        var places = new StartPlaces([new MapStartPlaces(1, [new StartPlace(120, 640, Team: 1), new StartPlace(880, 655, Team: 2)])]);
        var services = Services(time: new ManualTime(), startPlaces: places);
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await TeamRoomAsync(host, guest);
        await StartedAsync(host, host, guest);
        await host.SendAsync(Loading());
        await guest.SendAsync(Loading());
        await TeamTurnToldAsync(0, host, guest);

        await host.SendAsync(new PcGamePlayDeathByDrop(0, 0x0506, 0x0708));

        await guest.ReceiveAsync<PcGamePlayDeathByDrop>(PcGamePlayDeathByDrop.TryRead);
        await EveryoneToldAsync(new PcGamePlayMakeGhost(0, 120, 640, 0), PcGamePlayMakeGhost.TryRead, host, guest);
    }

    [Fact]
    public async Task AGhostOfACharacterThatHasNotMovedFacesTheWayItStarted()
    {
        var places = new StartPlaces([new MapStartPlaces(1, [new StartPlace(120, 640, Team: 1), new StartPlace(880, 655, Team: 2)])]);
        var services = Services(time: new ManualTime(), startPlaces: places);
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await TeamRoomAsync(host, guest);
        await StartedAsync(host, host, guest);
        await host.SendAsync(Loading());
        await guest.SendAsync(Loading());
        await TeamTurnToldAsync(0, host, guest);
        await ShotAsync(host, 0, guest);

        // The guest's character started at the right of the map, so it faces left.
        await guest.SendAsync(new PqGamePlayMakeGhost(2));

        await EveryoneToldAsync(new PcGamePlayMakeGhost(2, 880, 655, Direction: 0x01), PcGamePlayMakeGhost.TryRead, host, guest);
    }

    [Fact]
    public async Task EachCharacterOnTheRandomWeaponHasOneDrawnForItAlone()
    {
        var chance = new ScriptedChance(Seed);
        var services = Services(random: chance);
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await TeamRoomAsync(host, guest);
        foreach (var player in new[] { host, guest })
        {
            var pick = new PqGameSessionChangeWeapon(player.CharacterIds[0], MatchRules.RandomWeapon);
            await player.SendAsync(pick);
            await EveryoneToldAsync(new PcGameSessionChangeWeapon(pick.CharacterId, pick.WeaponId), PcGameSessionChangeWeapon.TryRead, host, guest);
        }

        chance.Draws.Enqueue(3);
        chance.Draws.Enqueue(12);
        var start = await StartedAsync(host, host, guest);

        Assert.Equal([(ushort)3, 100], start.Players.Select(player => player.WeaponId));
        Assert.Equal([14, 14], chance.DrawnAmong);
    }

    [Fact]
    public async Task AMatchSendsTheConfiguredHealthAndAmmoAtStartAndWindAndAmmoOnTheFirstTurn()
    {
        var matches = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Matches:StartingHp"] = "1400",
                ["Matches:MaxAmmo"] = "80",
                ["Matches:TurnAmmo"] = "6",
                ["Matches:TurnWind"] = "12",
                ["Matches:PlacedItemBoxesPerTurn"] = "0",
            })
            .Build()
            .GetRequiredSection(MatchOptions.Section)
            .Get<MatchOptions>()!;
        var chance = new ScriptedChance(Seed);
        var services = Services(time: new ManualTime(), random: chance, matches: matches);
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await TeamRoomAsync(host, guest);

        var start = await StartedAsync(host, host, guest);

        Assert.Equal(2, start.Players.Count);
        Assert.All(start.Players, player => Assert.Equal((1400u, 1400u, (ushort)80), (player.Hp, player.MaxHp, player.MaxAmmo)));
        await host.SendAsync(Loading(0));
        await guest.SendAsync(Loading(2));

        foreach (var player in new[] { host, guest })
        {
            var turn = await player.ReceiveAsync<PcGamePlayTurnStart>(PcGamePlayTurnStart.TryRead);
            Assert.Equal(((byte)0, 12u, (ushort)6), (turn.TurnSlot, turn.Wind, turn.AmmoAddition));
        }

        Assert.Empty(chance.DrawnAmong);
        await QuietAsync(host, guest);
    }

    [Fact]
    public async Task EachTurnDrawsWindFromTheInclusiveRangeAndSendsItToEveryone()
    {
        var matches = new MatchOptions { PlacedItemBoxesPerTurn = 0 };
        var chance = new ScriptedChance(Seed);
        chance.Draws.Enqueue(0);
        chance.Draws.Enqueue(200);
        var services = Services(time: new ManualTime(), random: chance, matches: matches);
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await TeamRoomAsync(host, guest);
        await StartedAsync(host, host, guest);

        await host.SendAsync(Loading(0));
        await guest.SendAsync(Loading(2));
        await WindToldAsync(0, -100, host, guest);

        var pass = new PcGamePlayPassTurn(0, 0x0102, 0x0304, 0x01, 0x05060708);
        await host.SendAsync(pass);
        Assert.Equal(pass, await guest.ReceiveAsync<PcGamePlayPassTurn>(PcGamePlayPassTurn.TryRead));
        await EveryoneToldAsync(MatchRules.TurnEndOf(0), PcGamePlayTurnEnd.TryRead, host, guest);
        await WindToldAsync(2, 100, host, guest);

        Assert.Equal([201, 201], chance.DrawnAmong);
        await QuietAsync(host, guest);
    }

    [Theory]
    [InlineData(GameMode.Items)]
    [InlineData(GameMode.NoItems)]
    public async Task AMatchWithoutCaptainsNamesNoCaptainForEitherTeam(GameMode gameMode)
    {
        var services = Services();
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var second = await ArriveAsync(services, ChannelId, "Rồng");
        await using var third = await ArriveAsync(services, ChannelId, "Linh");
        await using var fourth = await ArriveAsync(services, ChannelId, "Hoang");
        await TeamRoomAsync(gameMode, host, second, third, fourth);

        var start = await StartedAsync(host, host, second, third, fourth);

        // Every slot from 0 to 3 holds a character, so a captain named for either team
        // would be one of them, and would fire every shot twice.
        Assert.Equal([(byte)0, 1, 2, 3], start.Players.Select(player => player.SlotIndex));
        Assert.Equal([(byte)0xFF, 0xFF, 0xFF], start.CaptainSlots);
        await QuietAsync(host, second, third, fourth);
    }

    [Fact]
    public async Task AHostStartsAMatchBetweenTeamsOfDifferentSizesAndTheTeamsStillTakeTurns()
    {
        var services = Services(time: new ManualTime());
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var pair = await ArriveAsync(services, ChannelId, "Rồng", "Hoang");

        // One against two: the pair sits together on the other team.
        await TeamRoomAsync(host, pair);
        var start = await StartedAsync(host, host, pair);

        Assert.Equal([(byte)0, 2, 3], start.Players.Select(player => player.SlotIndex));
        await host.SendAsync(Loading(0));
        await pair.SendAsync(Loading(2, 3));
        await TeamTurnToldAsync(0, host, pair);

        // The host's character plays every other turn, between the pair's two.
        await TeamPassedAsync(host, 0, 2, host, pair);
        await TeamPassedAsync(pair, 2, 0, host, pair);
        await TeamPassedAsync(host, 0, 3, host, pair);
        await QuietAsync(host, pair);
    }

    [Fact]
    public async Task AStartIsDroppedWhileAnotherPlayerIsNotReadyWhateverTheTeamSizes()
    {
        var services = Services();
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var pair = await ArriveAsync(services, ChannelId, "Rồng", "Hoang");
        var number = (await CreatedAsync(host)).Room.RoomNumber;

        // One against two, the pair not ready.
        await SeatedAsync(pair, number, host);
        await host.SendAsync(new PqGameSessionStartGame());

        await QuietAsync(host, pair);
    }

    [Fact]
    public async Task AHostAloneStartsAMatchOfOneTeamThatPlaysEveryTurnAndLosesOnceItHasNobodyLeft()
    {
        var services = Services(time: new ManualTime());
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await TeamRoomAsync(host);

        // One against none: the second team has no character, so no turn ever goes to it.
        var start = await StartedAsync(host, host);

        Assert.Equal([(byte)0], start.Players.Select(player => player.SlotIndex));
        await host.SendAsync(Loading(0));
        await TeamTurnToldAsync(0, host);
        await TeamPassedAsync(host, 0, 0, host);

        // A team that never had a character is never out, so the match ends once the first
        // team is, and the second team wins it.
        await host.SendAsync(new PcGamePlayGiveUp());
        await EndToldAsync(2, [new SeatOf(host, 0, GaveUp: true)], host);
        await QuietAsync(host);
    }

    [Fact]
    public async Task AMapPickedIsPlayedAsPicked()
    {
        var services = Services();
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await TeamRoomAsync(host, guest);
        await MapPickedAsync(host, 7, host, guest);

        var start = await StartedAsync(host, host, guest);

        Assert.Equal(7, start.MapId);
    }

    [Fact]
    public async Task ARandomPickIsPlayedOnAMapDrawnEvenlyFromItsGroupAndTheExtrasAndTheRoomStillShowsIt()
    {
        var chance = new ScriptedChance(Seed);
        chance.Draws.Enqueue(6);
        var services = Services(random: chance, startPlaces: new StartPlaces(
        [
            new MapStartPlaces(201, [new StartPlace(1, 2)]),
            new MapStartPlaces(300, [new StartPlace(120, 640, Team: 1), new StartPlace(880, 655, Team: 2)]),
        ]));
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await using var late = await ArriveAsync(services, ChannelId, "Linh");
        await TeamRoomAsync(host, guest);
        await MapPickedAsync(host, 201, host, guest);
        await EnterLobbyAsync(late);

        var start = await StartedAsync(host, host, guest);

        // The six maps of its group the channel offers, then the two extras: the seventh is
        // the first extra. Everyone starts at the places of the map drawn, not of the pick.
        Assert.Equal(8, chance.DrawnAmong[0]);
        Assert.Equal(300, start.MapId);
        Assert.Equal([(120, 640), (880, 655)], start.Players.Select(player => (player.X, player.Y)));
        var change = Assert.Single((await late.ReceiveAsync<PcLobbyUpdateRoomList>(PcLobbyUpdateRoomList.TryRead)).Changes);
        Assert.Equal((RoomStatus.Playing, (ushort)201), (change.Room!.Status, change.Room.MapId));
        await QuietAsync(host, guest, late);
    }

    [Fact]
    public async Task EachMatchOnARandomPickDrawsItsMapAgain()
    {
        var chance = new ScriptedChance(Seed);
        var services = Services(random: chance);
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await TeamRoomAsync(host, guest);
        await MapPickedAsync(host, 201, host, guest);
        Assert.Equal(7, (await StartedAsync(host, host, guest)).MapId);
        await guest.SendAsync(new PcGamePlayGiveUp());
        await EndToldAsync(1, [new SeatOf(host, 0), new SeatOf(guest, 2, GaveUp: true)], host, guest);
        await PickAsync(host, host, guest, card: 0, slot: 0);
        await PickAsync(guest, host, guest, card: 1, slot: 2);
        await guest.SendAsync(new PqGameSessionReady(IsReady: true));
        await ReadyToldAsync(guest, host, guest);
        chance.Draw = 1;

        var start = await StartedAsync(host, host, guest);

        Assert.Equal(8, start.MapId);
    }

    [Fact]
    public async Task TheFirstTurnWaitsForEveryClientToReportTheMatchLoadedAndGoesToTheLowestSlot()
    {
        var services = Services(time: new ManualTime());
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await TeamRoomAsync(host, guest);
        await StartedAsync(host, host, guest);

        await guest.SendAsync(Loading(2));
        await QuietAsync(host, guest);

        await host.SendAsync(Loading(0));
        await TeamTurnToldAsync(0, host, guest);
        await QuietAsync(host, guest);
    }

    [Fact]
    public async Task TheOthersAreGivenTheLoadWaitOnceTheFirstClientHasReported()
    {
        var clock = new ManualTime();
        var services = Services(time: clock);
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await TeamRoomAsync(host, guest);
        await StartedAsync(host, host, guest);
        await guest.SendAsync(Loading(2));
        await QuietAsync(host, guest);

        clock.Advance(SessionHarness.ShippedMatchOptions().LoadWait - Tick);
        await QuietAsync(host, guest);

        clock.Advance(Tick);
        await TeamTurnToldAsync(0, host, guest);

        // The client that reports once the turn has started changes nothing, nor does a second report.
        await host.SendAsync(Loading(0));
        await guest.SendAsync(Loading(2));
        await QuietAsync(host, guest);
    }

    [Fact]
    public async Task TheFirstTurnStartsOnceTheLongestLoadIsOverWhenNoClientReports()
    {
        var clock = new ManualTime();
        var services = Services(time: clock);
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await TeamRoomAsync(host, guest);
        await StartedAsync(host, host, guest);

        clock.Advance(SessionHarness.ShippedMatchOptions().LongestLoad - Tick);
        await QuietAsync(host, guest);

        clock.Advance(Tick);
        await TeamTurnToldAsync(0, host, guest);
        await QuietAsync(host, guest);
    }

    [Fact]
    public async Task TheLoadWaitNeverRunsPastTheLongestLoad()
    {
        var clock = new ManualTime();
        var services = Services(time: clock);
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await TeamRoomAsync(host, guest);
        await StartedAsync(host, host, guest);
        var left = TimeSpan.FromSeconds(2);
        clock.Advance(SessionHarness.ShippedMatchOptions().LongestLoad - left);

        await guest.SendAsync(Loading(2));
        await QuietAsync(host, guest);

        clock.Advance(left - Tick);
        await QuietAsync(host, guest);
        clock.Advance(Tick);
        await TeamTurnToldAsync(0, host, guest);
    }

    [Fact]
    public async Task AReportNamingAnotherPlayersSlotStillCountsItsClientAsLoaded()
    {
        var services = Services(time: new ManualTime());
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await TeamRoomAsync(host, guest);
        await StartedAsync(host, host, guest);
        await host.SendAsync(Loading(0));

        await guest.SendAsync(new PcGamePlayLoadingDone([new LoadedCharacter(0, 0x0102, 0x0304)]));

        await TeamTurnToldAsync(0, host, guest);

        // Where it said the host's character stands was not taken: the host's ghost is where
        // the host's own client last put it.
        await host.SendAsync(new PcGamePlayDeathByDrop(0, 0x0506, 0x0708));
        await guest.ReceiveAsync<PcGamePlayDeathByDrop>(PcGamePlayDeathByDrop.TryRead);
        await EveryoneToldAsync(new PcGamePlayMakeGhost(0, MatchRules.StartX, MatchRules.StartY, 0), PcGamePlayMakeGhost.TryRead, host, guest);
    }

    [Fact]
    public async Task AClientLeavingWhileTheOthersLoadIsNoLongerWaitedFor()
    {
        var services = Services(time: new ManualTime());
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var second = await ArriveAsync(services, ChannelId, "Rồng");
        await using var third = await ArriveAsync(services, ChannelId, "Linh");
        await using var fourth = await ArriveAsync(services, ChannelId, "Hoang");
        await TeamRoomAsync(host, second, third, fourth);
        await StartedAsync(host, host, second, third, fourth);
        await host.SendAsync(Loading(0));
        await second.SendAsync(Loading(2));
        await third.SendAsync(Loading(1));
        await QuietAsync(host, second, third, fourth);

        Assert.Equal(LeaveResult.Left, await LeaveAsync(fourth));

        foreach (var player in new[] { host, second, third })
        {
            Assert.Equal(new PcGamePlayLeaveUser(3), await player.ReceiveAsync<PcGamePlayLeaveUser>(PcGamePlayLeaveUser.TryRead));
            Assert.Equal(
                new PcGameSessionUpdateSlot(SlotChange.Vacated, GameSlotInfo.Open(3), string.Empty),
                await player.ReceiveAsync<PcGameSessionUpdateSlot>(PcGameSessionUpdateSlot.TryRead));
        }

        await TeamTurnToldAsync(0, host, second, third);
        await QuietAsync(host, second, third, fourth);
    }

    [Fact]
    public async Task EachTeamsNextRoundGoesToTheOneWhoseTurnsTookTheLeastSoFarFirst()
    {
        var services = Services(time: new ManualTime());
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var second = await ArriveAsync(services, ChannelId, "Rồng");
        await using var third = await ArriveAsync(services, ChannelId, "Linh");
        await using var fourth = await ArriveAsync(services, ChannelId, "Hoang");
        Player[] everyone = [host, second, third, fourth];
        await AtFirstTurnOfFourAsync(host, second, third, fourth);

        await TeamPassedAsync(host, 0, 2, delay: 60, everyone);
        await TeamPassedAsync(second, 2, 1, delay: 10, everyone);
        await TeamPassedAsync(third, 1, 3, delay: 40, everyone);

        // The third player, in slot 1, was faster than the host; the second, in slot 2, than the fourth.
        await TeamPassedAsync(fourth, 3, 1, delay: 50, everyone);
        await TeamPassedAsync(third, 1, 2, delay: 30, everyone);
        await TeamPassedAsync(second, 2, 0, delay: 0, everyone);
        await TeamPassedAsync(host, 0, 3, delay: 5, everyone);

        // By now the host's turns took 65 in all, and the third player's 70.
        await TeamPassedAsync(fourth, 3, 0, delay: 0, everyone);
        await QuietAsync(everyone);
    }

    [Theory]
    [InlineData(69u, (byte)1)]
    [InlineData(71u, (byte)0)]
    public async Task ATurnTheServerPassesTookItsWholeTime(uint teammatesDelay, byte next)
    {
        var clock = new ManualTime();
        var services = Services(time: clock);
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var second = await ArriveAsync(services, ChannelId, "Rồng");
        await using var third = await ArriveAsync(services, ChannelId, "Linh");
        await using var fourth = await ArriveAsync(services, ChannelId, "Hoang");
        Player[] everyone = [host, second, third, fourth];
        await AtFirstTurnOfFourAsync(host, second, third, fourth);

        clock.Advance(SessionHarness.ShippedMatchOptions().TurnWait);
        await TeamTurnPassedAsync(0, 2, everyone);
        await TeamPassedAsync(second, 2, 1, everyone);
        await TeamPassedAsync(third, 1, 3, teammatesDelay, everyone);

        await TeamPassedAsync(fourth, 3, next, everyone);
        await QuietAsync(everyone);
    }

    [Fact]
    public async Task TheTeamsTakeTurnsEachGoingThroughItsCharactersInSlotOrderWhileTheirTurnsTakeAsLong()
    {
        var services = Services(time: new ManualTime());
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var second = await ArriveAsync(services, ChannelId, "Rồng");
        await using var third = await ArriveAsync(services, ChannelId, "Linh");
        await using var fourth = await ArriveAsync(services, ChannelId, "Hoang");
        Player[] everyone = [host, second, third, fourth];
        await AtFirstTurnOfFourAsync(host, second, third, fourth);

        await TeamPassedAsync(host, 0, 2, everyone);
        await TeamPassedAsync(second, 2, 1, everyone);
        await TeamPassedAsync(third, 1, 3, everyone);
        await TeamPassedAsync(fourth, 3, 0, everyone);
        await QuietAsync(everyone);
    }

    [Fact]
    public async Task BothCharactersOfAConnectionPlayForTheirTeamEachInItsTurn()
    {
        var services = Services(time: new ManualTime());
        await using var first = await ArriveAsync(services, ChannelId, "Kimi", "Linh");
        await using var second = await ArriveAsync(services, ChannelId, "Rồng", "Hoang");
        await TeamRoomAsync(first, second);

        var start = await StartedAsync(first, first, second);
        Assert.Equal([(byte)0, 1, 2, 3], start.Players.Select(player => player.SlotIndex));
        await first.SendAsync(Loading(0, 1));
        await second.SendAsync(Loading(2, 3));
        await TeamTurnToldAsync(0, first, second);

        await TeamPassedAsync(first, 0, 2, first, second);
        await TeamPassedAsync(second, 2, 1, first, second);
        await TeamPassedAsync(first, 1, 3, first, second);
        await QuietAsync(first, second);
    }

    [Fact]
    public async Task ACharacterDyingInAShotBecomesAGhostOfItsTeamAndATeamWithNobodyLeftLosesOnceTheShotIsPlayed()
    {
        var services = Services(time: new ManualTime());
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await AtFirstTeamTurnAsync(host, guest);
        await ShotAsync(host, 0, guest);

        await guest.SendAsync(new PqGamePlayMakeGhost(2));

        await EveryoneToldAsync(new PcGamePlayMakeGhost(2, MatchRules.StartX, MatchRules.StartY, 0), PcGamePlayMakeGhost.TryRead, host, guest);
        await QuietAsync(host, guest);

        await FinishedAsync(0, host, guest);
        await EndToldAsync(1, [new SeatOf(host, 0), new SeatOf(guest, 2)], host, guest);
        await QuietAsync(host, guest);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AShotTakingTheLastOfBothTeamsOutIsWonByTheShootersTeam(bool guestShoots)
    {
        var services = Services(time: new ManualTime());
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await AtFirstTeamTurnAsync(host, guest);
        var hostAt = (X: MatchRules.StartX, Y: MatchRules.StartY);
        if (guestShoots)
        {
            // The host's pass says where its character stands.
            await TeamPassedAsync(host, 0, 2, host, guest);
            hostAt = (0x0102, 0x0304);
        }

        var (shooter, other, slot, team) = guestShoots ? (guest, host, (byte)2, (byte)2) : (host, guest, (byte)0, (byte)1);
        await ShotAsync(shooter, slot, other);
        await host.SendAsync(new PqGamePlayMakeGhost(0));
        await EveryoneToldAsync(new PcGamePlayMakeGhost(0, hostAt.X, hostAt.Y, 1), PcGamePlayMakeGhost.TryRead, host, guest);
        await guest.SendAsync(new PqGamePlayMakeGhost(2));
        await EveryoneToldAsync(new PcGamePlayMakeGhost(2, MatchRules.StartX, MatchRules.StartY, guestShoots ? (byte)1 : (byte)0), PcGamePlayMakeGhost.TryRead, host, guest);

        await FinishedAsync(slot, host, guest);

        await EndToldAsync(team, [new SeatOf(host, 0), new SeatOf(guest, 2)], host, guest);
        await QuietAsync(host, guest);
    }

    [Fact]
    public async Task AFallTakingATeamsLastCharacterOutEndsTheMatchAtOnce()
    {
        var services = Services(time: new ManualTime());
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await AtFirstTeamTurnAsync(host, guest);
        var fall = new PcGamePlayDeathByDrop(0, 0x0506, 0x0708);

        await host.SendAsync(fall);

        Assert.Equal(fall, await guest.ReceiveAsync<PcGamePlayDeathByDrop>(PcGamePlayDeathByDrop.TryRead));
        await EveryoneToldAsync(new PcGamePlayMakeGhost(0, MatchRules.StartX, MatchRules.StartY, 0), PcGamePlayMakeGhost.TryRead, host, guest);
        await EndToldAsync(2, [new SeatOf(host, 0), new SeatOf(guest, 2)], host, guest);
        await QuietAsync(host, guest);
    }

    [Fact]
    public async Task ATeamLosesOnceEveryOneOfItsPlayersHasGivenUp()
    {
        var services = Services(time: new ManualTime());
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var second = await ArriveAsync(services, ChannelId, "Rồng");
        await using var third = await ArriveAsync(services, ChannelId, "Linh");
        await using var fourth = await ArriveAsync(services, ChannelId, "Hoang");
        Player[] everyone = [host, second, third, fourth];
        await TeamRoomAsync(host, second, third, fourth);
        await StartedAsync(host, everyone);

        // The first team still has the host.
        await third.SendAsync(new PcGamePlayGiveUp());
        await QuietAsync(everyone);

        await host.SendAsync(new PcGamePlayGiveUp());
        await EndToldAsync(2, [new SeatOf(host, 0, GaveUp: true), new SeatOf(second, 2), new SeatOf(third, 1, GaveUp: true), new SeatOf(fourth, 3)], everyone);
        await QuietAsync(everyone);
    }

    [Fact]
    public async Task ATeamLosesWhenItsLastPlayerLeaves()
    {
        var services = Services(time: new ManualTime());
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await AtFirstTeamTurnAsync(host, guest);

        Assert.Equal(LeaveResult.Left, await LeaveAsync(guest));

        Assert.Equal(new PcGamePlayLeaveUser(2), await host.ReceiveAsync<PcGamePlayLeaveUser>(PcGamePlayLeaveUser.TryRead));
        Assert.Equal(
            new PcGameSessionUpdateSlot(SlotChange.Vacated, GameSlotInfo.Open(2), string.Empty),
            await host.ReceiveAsync<PcGameSessionUpdateSlot>(PcGameSessionUpdateSlot.TryRead));
        await EndToldAsync(1, [new SeatOf(host, 0)], host);
        await QuietAsync(host, guest);
    }

    [Theory]
    [InlineData(GameMode.Items)]
    [InlineData(GameMode.NoItems)]
    public async Task EveryTurnLetsAsManyItemBoxesDropAsTheServerIsSetToWithItemsOrWithout(GameMode gameMode)
    {
        // Without items, a box caught fills the catcher's team gauge instead, so boxes drop
        // just the same.
        var matches = SessionHarness.ShippedMatchOptions();
        matches.ItemBoxesPerTurn = 3;
        var services = Services(time: new ManualTime(), matches: matches);
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await TeamRoomAsync(gameMode, host, guest);
        await StartedAsync(host, host, guest);
        await host.SendAsync(Loading(0));

        await guest.SendAsync(Loading(2));

        await BoxesThenTurnAsync(0, shotBoxes: 3, ghostMoves: [], host, guest);

        // The next turn too, which starts once the first has passed.
        var pass = new PcGamePlayPassTurn(0, 0x0102, 0x0304, 0x01, 0x05060708);
        await host.SendAsync(pass);
        Assert.Equal(pass, await guest.ReceiveAsync<PcGamePlayPassTurn>(PcGamePlayPassTurn.TryRead));
        foreach (var player in new[] { host, guest })
        {
            await player.ReceiveAsync<PcGamePlayTurnEnd>(PcGamePlayTurnEnd.TryRead);
            await BoxesThenTurnAsync(2, shotBoxes: 3, ghostMoves: [], player);
        }

        await QuietAsync(host, guest);
    }

    [Fact]
    public async Task TheTurnCountStaysAtNoneBetweenTeams()
    {
        var services = Services(time: new ManualTime());
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await AtFirstTeamTurnAsync(host, guest);

        await ShotAsync(host, 0, guest);
        await FinishedAsync(0, host, guest);

        await TeamTurnPassedAsync(0, 2, host, guest);
    }

    [Fact]
    public async Task AShotWhoseWeaponLeavesEffectsReachesTheOtherClientByteForByteAndTheMatchGoesOn()
    {
        var services = Services(time: new ManualTime());
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await AtFirstTeamTurnAsync(host, guest);

        // As a weapon whose missiles carry effects fires it: a missile hits the guest, which
        // every client then gives the shot's effects. One effect's values are a NaN with a
        // payload and a negative zero, so a value passed on with any bit changed shows. They
        // go on the wire as bits, as a client sends them: a float built from them in code can
        // lose them first, since an optimizing compiler may work it out ahead.
        var shot = Encoded.Bytes(new PcGamePlayScenario(
            Direction: 0x01,
            FiringSlot: 0,
            new GameScenario(
                SlotIndex: 0,
                ActionType: 0x02,
                [
                    new GameScenarioCommandFire(0, 0x00, 0x0100, 0, 0x00, 0x03, 0x0201, 0x0302, 0x0100, 1f, 0x00, 0x0405, 0x01, 0x0201, 0x0302, 0x0201, 0x0302, 0x01, 0),
                    new GameScenarioCommandDamage(2, 0x04, 0x0200, 0x0300, 0x0102, 0x0304, 0x0506, 0x0708),
                    new GameScenarioCommand(0, 0x08, 0x0D0E, 0),
                ],
                [0x0102],
                [new WeaponEffect(0x02, 20f, 0f, 3, 0), new WeaponEffect(0x00, 0f, 0f, 0, 2)],
                WeaponFlags: 0x0F10,
                InitialAngle: 0x11121314,
                [2],
                Seed: 0x15161718),
            Delay: 0x191A1B1C,
            AmmoAddition: 0x1D1E,
            new IntegrityReport(0x1F202122, 0x23242526, 0x27, 0x28292A2B, 0x2C2D2E2F, 0x30313233)).Write);

        // The second effect's two values: after its id and its type, the only effect of type 0.
        byte[] secondEffectHead = [.. Encoded.UInt32(WeaponEffect.RegistryId), 0x00];
        var secondEffect = shot.AsSpan().IndexOf(secondEffectHead);
        Assert.True(secondEffect > 0);
        var amount = secondEffect + secondEffectHead.Length;
        Encoded.UInt32(0x7FA00001).CopyTo(shot, amount);
        Encoded.UInt32(0x80000000).CopyTo(shot, amount + sizeof(float));

        await host.Client.SendBodyAsync(shot);

        Assert.Equal(shot, await guest.Client.ReceiveBodyAsync());
        await QuietAsync(host, guest);

        await FinishedAsync(0, host, guest);
        await TeamTurnPassedAsync(0, 2, host, guest);
        await QuietAsync(host, guest);
    }

    [Fact]
    public async Task AMissionsRequestsAreDroppedInAMatchBetweenTeams()
    {
        var services = Services(time: new ManualTime());
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await TeamRoomAsync(host, guest);
        await StartedAsync(host, host, guest);

        // While the clients load, when a mission asks for its first level.
        await host.SendAsync(Asking(1));
        await guest.SendAsync(new PqGameSessionMissionLevelReady(1));
        await QuietAsync(host, guest);

        // The match's first turn still starts once both have loaded, and its turns are dropped too.
        await host.SendAsync(Loading(0));
        await guest.SendAsync(Loading(2));
        await TeamTurnToldAsync(0, host, guest);
        await host.SendAsync(Asking(1));
        await guest.SendAsync(new PqGameSessionMissionLevelReady(0));
        await host.SendAsync(Asking(PqGameSessionStartMissionLevel.NoNextLevel));
        await QuietAsync(host, guest);
    }

    // The host picks map, and every one of players is told the room's new options.
    private static async Task MapPickedAsync(Player host, ushort map, params Player[] players)
    {
        await host.SendAsync(new PqGameSessionChangeGameOption(map, GameMode.Items, ChanceMode.Bonus, 0xFF));
        await EveryoneToldAsync(new PcGameSessionChangeGameOption(map, GameMode.Items, ChanceMode.Bonus, 0xFF), PcGameSessionChangeGameOption.TryRead, players);
    }

    private static async Task WindToldAsync(byte slot, int wind, params Player[] players)
    {
        foreach (var player in players)
        {
            var turn = await player.ReceiveAsync<PcGamePlayTurnStart>(PcGamePlayTurnStart.TryRead);
            Assert.Equal((slot, unchecked((uint)wind)), (turn.TurnSlot, turn.Wind));
        }
    }

    // Starts a match of two against two, the host in slot 0, the third player in slot 1 and
    // the second and the fourth in slots 2 and 3 against them, up to the host's first turn.
    private static async Task AtFirstTurnOfFourAsync(Player host, Player second, Player third, Player fourth)
    {
        Player[] everyone = [host, second, third, fourth];
        await TeamRoomAsync(host, second, third, fourth);
        await StartedAsync(host, everyone);
        await host.SendAsync(Loading(0));
        await second.SendAsync(Loading(2));
        await third.SendAsync(Loading(1));
        await fourth.SendAsync(Loading(3));
        await TeamTurnToldAsync(0, everyone);
    }
}
