using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Matches;
using OpenTaan.GameServer.Sessions;
using OpenTaan.GameServer.SoulMates;
using OpenTaan.Protocol;
using OpenTaan.Protocol.Accounts;
using OpenTaan.Protocol.Characters;
using OpenTaan.Protocol.GamePlay;
using OpenTaan.Protocol.Matches;
using OpenTaan.Protocol.Results;
using OpenTaan.Protocol.Rooms;
using OpenTaan.Protocol.SoulMates;
using static OpenTaan.Tests.GameServer.Matching;
using static OpenTaan.Tests.GameServer.Playing;

namespace OpenTaan.Tests.GameServer;

public sealed class SoulMateMatchFlowTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(100u, 50u)]
    [InlineData(37u, 12u)]
    public async Task BothSameTeamPairsAccrueTheirConfiguredAwardOnceAndAnOpposingPairGetsNothing(uint winPoints, uint lossPoints)
    {
        var rewards = SessionHarness.ShippedRewardOptions();
        rewards.SoulMateWinPoints = winPoints;
        rewards.SoulMateLossPoints = lossPoints;
        var (services, soulMates) = PointsServices(rewards);
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var second = await ArriveAsync(services, ChannelId, "Rồng");
        await using var third = await ArriveAsync(services, ChannelId, "Linh");
        await using var fourth = await ArriveAsync(services, ChannelId, "Hoang");
        Player[] everyone = [host, second, third, fourth];
        await PairAsync(soulMates, host, third);
        await PairAsync(soulMates, second, fourth);
        await PairAsync(soulMates, host, second);

        await TeamRoomAsync(host, second, third, fourth);
        await StartedAsync(host, everyone);
        await host.SendAsync(Loading(0));
        await second.SendAsync(Loading(2));
        await third.SendAsync(Loading(1));
        await fourth.SendAsync(Loading(3));
        await TeamTurnToldAsync(0, everyone);
        await ShotAsync(host, 0, second, third, fourth);
        await GhostAsync(second, 2, direction: 0, everyone);
        await GhostAsync(fourth, 3, direction: 0, everyone);
        await FinishedAsync(0, everyone);
        await EndToldAsync(1, [new SeatOf(host, 0), new SeatOf(second, 2), new SeatOf(third, 1), new SeatOf(fourth, 3)], everyone);
        await AssertSoulPointUpdateAsync(host, winPoints);
        await AssertSoulPointUpdateAsync(third, winPoints);
        await AssertSoulPointUpdateAsync(second, lossPoints);
        await AssertSoulPointUpdateAsync(fourth, lossPoints);

        // Extra acknowledgements for the same shot cannot award the settled pair again.
        await FinishedAsync(0, host);
        await QuietAsync(everyone);
        await AssertPairPointsAsync(soulMates, host, third, winPoints);
        await AssertPairPointsAsync(soulMates, second, fourth, lossPoints);
        await AssertPairPointsAsync(soulMates, host, second, 0);

        // A fresh client gets both counters when it materializes the relationship.
        var account = Assert.Single(host.Connection.Session.Accounts);
        await host.DisposeAsync();
        await host.Connection.ClosedReason();
        await using var fresh = await SessionHarness.ConnectAsync(services, Cancel);
        await fresh.Client.SendAsync(new PqUserLogin(
            [new LoginAccountInfo(account.EmailAddress, new Secret("digest"), 0, string.Empty)], new ConnectionAddress(0, 0), 0));
        var login = Assert.IsType<PrUserLoginSucceeded>(await fresh.Client.ReceiveAsync(PrUserLogin.TryRead));
        Assert.Equal(winPoints, Assert.Single(Assert.Single(login.Catalogs).Characters).SoulPoints);
        await fresh.Client.SendAsync(new PqSelectCharacter(host.CharacterIds));
        var selected = await fresh.Client.ReceiveAsync(PrSelectCharacter.TryRead);
        Assert.Equal(winPoints, Assert.Single(selected.Characters).SoulPoints);
        var returned = new Player(fresh, login.LocalPlayerId, selected.Characters, host.Appearances);
        await EnterLobbyAsync(returned);
        var mates = (await returned.ReceiveAsync(PcSoulMateAddSoulMate.TryRead)).MateInfos;
        var awarded = Assert.Single(mates, mate => mate.MateId == third.CharacterIds[0]);
        Assert.Equal((winPoints, winPoints), (awarded.TotalSoulPoints, awarded.WeeklySoulPoints));
        await AssertSoulPointUpdateAsync(returned, winPoints);
    }

    [Fact]
    public async Task TheDayTwoBecameSoulMatesIsTheOneTheHostsClockHad()
    {
        // At three in the morning in Hanoi, when it was still the day before in UTC, and seen two days later.
        var hanoi = TimeZoneInfo.CreateCustomTimeZone("Test +07:00", TimeSpan.FromHours(7), "Test +07:00", "Test +07:00");
        var characters = new InMemoryCharacterStore();
        var soulMates = new InMemorySoulMateStore(characters, new FixedTime(new DateTimeOffset(2026, 12, 28, 20, 0, 0, TimeSpan.Zero)));
        var services = SessionHarness.Services(requireRegistration: false, characterStore: characters, soulMateStore: soulMates,
            channelOptions: Channels(), time: new FixedTime(new DateTimeOffset(2026, 12, 31, 9, 30, 0, TimeSpan.Zero), hanoi));
        await using var one = await ArriveAsync(services, ChannelId, "Kimi");
        await using var other = await ArriveAsync(services, ChannelId, "Linh");
        await PairAsync(soulMates, one, other);

        await EnterLobbyAsync(one);

        var mate = Assert.Single((await one.ReceiveAsync(PcSoulMateAddSoulMate.TryRead)).MateInfos);
        Assert.Equal(GameDateTime.FromDateTime(new DateTime(2026, 12, 29, 3, 0, 0, DateTimeKind.Unspecified)), mate.RelationshipStartDate);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWinningPairGetsNothingWhenOnePartnerLeavesOrGivesUp(bool leaves)
    {
        var (services, soulMates) = PointsServices();
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var opponent = await ArriveAsync(services, ChannelId, "Rồng");
        await using var mate = await ArriveAsync(services, ChannelId, "Linh");
        await PairAsync(soulMates, host, mate);

        await TeamRoomAsync(host, opponent, mate);
        await StartedAsync(host, host, opponent, mate);
        if (leaves)
        {
            await LeaveAsync(mate);
            foreach (var player in (Player[])[host, opponent])
            {
                Assert.Equal(new PcGamePlayLeaveUser(1), await player.ReceiveAsync(PcGamePlayLeaveUser.TryRead));
                await player.ReceiveAsync(PcGameSessionUpdateSlot.TryRead);
            }
        }
        else
        {
            await mate.SendAsync(new PcGamePlayGiveUp());
            await QuietAsync(mate);
        }

        await opponent.SendAsync(new PcGamePlayGiveUp());
        if (leaves)
        {
            await EndToldAsync(1, [new SeatOf(host, 0), new SeatOf(opponent, 2, GaveUp: true)], host, opponent);
        }
        else
        {
            await EndToldAsync(1,
                [new SeatOf(host, 0), new SeatOf(opponent, 2, GaveUp: true), new SeatOf(mate, 1, GaveUp: true)], host, opponent, mate);
        }

        await QuietAsync(host, opponent, mate);
        await AssertPairPointsAsync(soulMates, host, mate, 0);
    }

    [Fact]
    public async Task ACooperativePairThatFinishesALostMissionAccruesTheLossAward()
    {
        var (services, soulMates) = PointsServices();
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var mate = await ArriveAsync(services, ChannelId, "Linh");
        Player[] everyone = [host, mate];
        await PairAsync(soulMates, host, mate);

        await MissionRoomAsync(host, mate);
        await StartedAsync(host, everyone);
        await LevelBegunAsync(1, everyone);
        await FirstTurnAsync(1, 0, everyone);
        await ShotAsync(host, 0, mate);
        await GhostAsync(host, 0, direction: 1, everyone);
        await GhostAsync(mate, 1, direction: 0, everyone);
        await FinishedAsync(0, everyone);
        await EndMissionToldAsync(MatchRules.MissionsTeam,
            [new SeatOf(host, 0, Damage: 0x0506, HitRate: 1f), new SeatOf(mate, 1)], everyone);

        await AssertSoulPointUpdateAsync(host, 50);
        await AssertSoulPointUpdateAsync(mate, 50);
        await QuietAsync(everyone);
        await AssertPairPointsAsync(soulMates, host, mate, 50);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnExistingSoulMateIsToldOnlyOfACommittedLevelIncrease(bool levelOnCard)
    {
        var characters = new InMemoryCharacterStore();
        var soulMates = new InMemorySoulMateStore(characters);
        var rewards = SessionHarness.ShippedRewardOptions();
        rewards.TeamMatchExperience = levelOnCard ? 40u : 200u;
        rewards.CardGoldWeight = 0;
        rewards.CardExperienceWeight = 1;
        rewards.CardExperienceFloor = 240;
        var services = SessionHarness.Services(requireRegistration: false, characterStore: characters,
            soulMateStore: soulMates, channelOptions: Channels(), rewardOptions: rewards);

        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await using var watcher = await ArriveAsync(services, OtherChannelId, "Linh");
        var hostId = Assert.Single(host.CharacterIds);
        var watcherId = Assert.Single(watcher.CharacterIds);
        Assert.Equal(SoulMateOutcome.Invited, (await soulMates.InviteAsync(hostId, "Linh", static _ => true, Cancel)).Outcome);
        Assert.Equal(SoulMateOutcome.Accepted, (await soulMates.AnswerAsync(watcherId, hostId, true, static _ => true, Cancel)).Outcome);

        await EnterLobbyAsync(watcher);
        var mate = Assert.Single((await watcher.ReceiveAsync(PcSoulMateAddSoulMate.TryRead)).MateInfos);
        Assert.Equal((hostId, (ushort)1), (mate.MateId, mate.MateLevel));

        await TeamRoomAsync(host, guest);
        await StartedAsync(host, host, guest);
        await guest.SendAsync(new PcGamePlayGiveUp());
        foreach (var player in (Player[])[host, guest])
        {
            await player.ReceiveAsync(PcResultSetReward.TryRead);
            await player.ReceiveAsync(PcGameSessionEndGame.TryRead);
        }

        var baseExperience = await host.ReceiveAsync(PcUpdateExp.TryRead);
        Assert.Equal(levelOnCard ? (ushort)1 : (ushort)2, baseExperience.Level);
        await host.ReceiveAsync(PcUpdateMoney.TryRead);
        foreach (var location in (string[])["Room", "Game", "Result"])
        {
            Assert.Equal(new PcSoulMateTellLogInOut(hostId, location, string.Empty, true),
                await watcher.ReceiveAsync(PcSoulMateTellLogInOut.TryRead));
        }

        if (levelOnCard)
        {
            await QuietAsync(watcher);
            await host.SendAsync(new PqResultSelectCard(5, 0));
            await EveryoneToldAsync(new PrResultSelectCard(5, 0), PrResultSelectCard.TryRead, host, guest);
            Assert.Equal((ushort)2, (await host.ReceiveAsync(PcUpdateExp.TryRead)).Level);
        }

        Assert.Equal(new PcSoulMateUpdateMateInfo(mate with { MateLevel = 2 }, string.Empty, 1),
            await watcher.ReceiveAsync(PcSoulMateUpdateMateInfo.TryRead));
        await QuietAsync(watcher);
    }

    private static (SessionServices Services, ISoulMateStore SoulMates) PointsServices(RewardOptions? rewards = null)
    {
        var time = new ManualTime();
        var characters = new InMemoryCharacterStore();
        var soulMates = new InMemorySoulMateStore(characters, time);
        return (SessionHarness.Services(requireRegistration: false, characterStore: characters, soulMateStore: soulMates,
            channelOptions: Channels(), time: time, rewardOptions: rewards), soulMates);
    }

    private static async Task PairAsync(ISoulMateStore soulMates, Player requester, Player target)
    {
        var first = Assert.Single(requester.Characters);
        var second = Assert.Single(target.Characters);
        Assert.Equal(SoulMateOutcome.Invited, (await soulMates.InviteAsync(first.CharacterId, second.Name, static _ => true, Cancel)).Outcome);
        Assert.Equal(SoulMateOutcome.Accepted,
            (await soulMates.AnswerAsync(second.CharacterId, first.CharacterId, true, static _ => true, Cancel)).Outcome);
    }

    private static async Task GhostAsync(Player owner, byte slot, byte direction, Player[] everyone)
    {
        await owner.SendAsync(new PqGamePlayMakeGhost(slot));
        await EveryoneToldAsync(new PcGamePlayMakeGhost(slot, MatchRules.StartX, MatchRules.StartY, direction), PcGamePlayMakeGhost.TryRead, everyone);
    }

    private static async Task AssertPairPointsAsync(ISoulMateStore soulMates, Player left, Player right, uint expected)
    {
        var first = Assert.Single(left.CharacterIds);
        var second = Assert.Single(right.CharacterIds);
        var firstRecord = Assert.Single(await soulMates.ListAsync(first, Cancel), record => record.CharacterId == second);
        var secondRecord = Assert.Single(await soulMates.ListAsync(second, Cancel), record => record.CharacterId == first);
        Assert.Equal((expected, expected), (firstRecord.TotalPoints, firstRecord.WeeklyPoints));
        Assert.Equal((expected, expected), (secondRecord.TotalPoints, secondRecord.WeeklyPoints));
    }

    private static async Task AssertSoulPointUpdateAsync(Player player, uint balance) =>
        Assert.Equal(new PcSoulMateUpdateSoulPoint(Assert.Single(player.CharacterIds), balance),
            await player.ReceiveAsync(PcSoulMateUpdateSoulPoint.TryRead));
}
