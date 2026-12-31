using OpenTaan.GameServer;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Friends;
using OpenTaan.GameServer.Matches;
using OpenTaan.GameServer.Quests;
using OpenTaan.GameServer.Rooms;
using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol.Characters;
using OpenTaan.Protocol.GamePlay;
using OpenTaan.Protocol.Matches;
using OpenTaan.Protocol.Quests;
using OpenTaan.Protocol.Results;
using OpenTaan.Protocol.Rooms;
using static OpenTaan.Tests.GameServer.Matching;
using static OpenTaan.Tests.GameServer.Playing;

namespace OpenTaan.Tests.GameServer;

/// <summary>What matches and result cards do for quests, through real sessions. Every quest is invented.</summary>
public sealed class QuestMatchFlowTests
{
    private const uint Trial = 71;
    private const uint Next = 72;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task BothPlayersHearOfPayThenNewQuestsThenGoalsThenTheQuestTheyCanClaim()
    {
        var rewards = SessionHarness.ShippedRewardOptions();
        rewards.TeamMatchExperience = 300;
        var server = new QuestServer(
        [
            Quest(Trial, new PlayMatchesGoal(1, Mode: GameMode.Items, TeamSize: 1), new ReachLevelGoal(2)),
            Quest(Next, new PlayMatchesGoal(1)) with { MinimumLevel = 2 },
        ], rewards);
        await using var host = await server.PlayerAsync("Kimi");
        await using var guest = await server.PlayerAsync("Rong");
        await AtFirstTeamTurnAsync(host, guest);

        await LastShotAsync(host, guest);

        foreach (var player in new[] { host, guest })
        {
            await player.ReceiveAsync<PcResultSetReward>(PcResultSetReward.TryRead);
            await player.ReceiveAsync<PcGameSessionEndGame>(PcGameSessionEndGame.TryRead);
            Assert.Equal(new PcUpdateExp(0, 2, 300, 300, 791), await player.ReceiveAsync<PcUpdateExp>(PcUpdateExp.TryRead));
            Assert.Equal(PcUpdateMoney.GoldOf(0, player == host ? 180u : 120u), await player.ReceiveAsync<PcUpdateMoney>(PcUpdateMoney.TryRead));
            var start = await player.ReceiveAsync<QcStart>(QcStart.TryRead);
            Assert.Equal((0, Next, 0), (start.CharacterSlot, start.QuestId, Assert.Single(start.Quest.Objectives).Count));
            await GoalAsync(player, 0);
            await GoalAsync(player, 1);
            Assert.Equal(new QcComplete(0, Trial), await player.ReceiveAsync<QcComplete>(QcComplete.TryRead));
        }

        await host.SendAsync(new QqReward(0, Trial, ChoiceIndex: null));
        Assert.Equal(new QrReward(0, Trial, QuestRewardStatus.Given, null), await host.ReceiveAsync<QrReward>(QrReward.TryRead));
        Assert.Equal(PcUpdateMoney.GoldOf(0, 230), await host.ReceiveAsync<PcUpdateMoney>(PcUpdateMoney.TryRead));
        await QuietAsync(host, guest);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task FriendsOnOppositeTeamsCountOnlyWhenBothPlayToTheEnd(bool confirmed, bool gaveUp)
    {
        var server = new QuestServer([Quest(Trial, new PlayMatchesGoal(1), new PlayWithFriendGoal(1))]);
        await using var host = await server.PlayerAsync("Kimi");
        await using var guest = await server.PlayerAsync("Rong");
        var owner = host.Characters[0];
        var peer = guest.Characters[0];
        Assert.Equal(FriendOutcome.Requested, (await server.Friends.RequestAsync(owner.CharacterId, peer.Name, Cancel)).Outcome);
        if (confirmed)
        {
            Assert.Equal(FriendOutcome.Confirmed, (await server.Friends.AdmitAsync(peer.CharacterId, owner.CharacterId, owner.Name, true, Cancel)).Outcome);
        }

        await AtFirstTeamTurnAsync(host, guest);
        if (gaveUp)
        {
            await guest.SendAsync(new PcGamePlayGiveUp());
        }
        else
        {
            await LastShotAsync(host, guest);
        }

        await EndToldAsync(1, [new SeatOf(host, 0), new SeatOf(guest, 2, GaveUp: gaveUp)], host, guest);
        await GoalAsync(host, 0);
        if (gaveUp)
        {
            Assert.Empty(Assert.Single((await server.QuestsAsync(peer.CharacterId)).Quests).Counts);
        }
        else
        {
            await GoalAsync(guest, 0);
            if (confirmed)
            {
                await EveryoneToldAsync(new QcObjectiveUpdate(0, Trial, 1, 1, 0, 0), QcObjectiveUpdate.TryRead, host, guest);
                await EveryoneToldAsync(new QcComplete(0, Trial), QcComplete.TryRead, host, guest);
            }
        }

        await QuietAsync(host, guest);
    }

    [Fact]
    public async Task BothMapsCountButOnlyTheWeaponDrawnForEachCharacterCounts()
    {
        var server = new QuestServer([Quest(Trial, new PlayMapGoal(201, 1), new PlayMapGoal(7, 1), new PlayWeaponGoal(3, 1), new PlayWeaponGoal(8, 1))]);
        await using var host = await server.PlayerAsync("Kimi");
        await using var guest = await server.PlayerAsync("Rong");
        await TeamRoomAsync(host, guest);
        await host.SendAsync(new PqGameSessionChangeGameOption(201, GameMode.Items, ChanceMode.Bonus, 0xFF));
        await EveryoneToldAsync(new PcGameSessionChangeGameOption(201, GameMode.Items, ChanceMode.Bonus, 0xFF), PcGameSessionChangeGameOption.TryRead, host, guest);
        foreach (var player in new[] { host, guest })
        {
            await player.SendAsync(new PqGameSessionChangeWeapon(player.CharacterIds[0], MatchRules.RandomWeapon));
            await WeaponToldAsync(player.CharacterIds[0], MatchRules.RandomWeapon, host, guest);
        }

        server.Chance.Draws.Enqueue(0);
        server.Chance.Draws.Enqueue(3);
        server.Chance.Draws.Enqueue(8);
        var start = await StartedAsync(host, host, guest);
        Assert.Equal(7, start.MapId);
        Assert.Equal([(ushort)3, 8], start.Players.Select(player => player.WeaponId));
        await host.SendAsync(Loading(0));
        await guest.SendAsync(Loading(2));
        await TeamTurnToldAsync(0, host, guest);
        await LastShotAsync(host, guest);

        await EndToldAsync(1, [new SeatOf(host, 0), new SeatOf(guest, 2)], host, guest);
        foreach (var player in new[] { host, guest })
        {
            await GoalAsync(player, 0);
            await GoalAsync(player, 1);
            await GoalAsync(player, player == host ? 2u : 3u);
        }

        await QuietAsync(host, guest);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task AMatchBetweenUnequalTeamsIsOfNeitherSize(byte size)
    {
        var server = new QuestServer([Quest(Trial, new PlayMatchesGoal(1, TeamSize: size), new PlayMatchesGoal(1))]);
        await using var host = await server.PlayerAsync("Kimi");
        await using var alone = await server.PlayerAsync("Rong");
        await using var mate = await server.PlayerAsync("Linh");
        await TeamRoomAsync(host, alone, mate);
        await StartedAsync(host, host, alone, mate);

        await alone.SendAsync(new PcGamePlayGiveUp());

        await EndToldAsync(1, [new SeatOf(host, 0), new SeatOf(mate, 1), new SeatOf(alone, 2, GaveUp: true)], host, alone, mate);
        await GoalAsync(host, 1);
        await GoalAsync(mate, 1);
        await QuietAsync(host, alone, mate);
    }

    [Fact]
    public async Task ABoxCountsOnceForTheShotOrTheGhostThatTookItOffTheField()
    {
        var server = new QuestServer([Quest(Trial, new CatchItemBoxesGoal(ItemBoxCatch.Shot, 2), new CatchItemBoxesGoal(ItemBoxCatch.Ghost, 2))]);
        await using var host = await server.PlayerAsync("Kimi");
        await using var guest = await server.PlayerAsync("Rong");
        await TeamRoomAsync(host, guest);
        await StartedAsync(host, host, guest);
        await host.SendAsync(Loading(0));
        await guest.SendAsync(Loading(2));
        var boxes = await TeamTurnToldAsync(0, host, guest);

        // The shot takes a box and drops another. Both catches are reported twice.
        var caught = CatchOf(0, boxes[0].ItemBoxId);
        var dropped = new GameScenarioCommandMakeItemBox(0, GameScenarioCommandMakeItemBox.Type, 200, 0, 17, 300, 600);
        var shot = ShotWith(caught, caught, dropped);
        await host.SendAsync(shot);
        await EveryoneToldAsync(shot, PcGamePlayScenario.TryRead, guest);
        await GhostAsync(host, guest);
        var taken = new PcGamePlayEatItemBox(2, CatchOf(2, dropped.ItemBoxId), TeamGauge: null);
        await guest.SendAsync(taken);
        await EveryoneToldAsync(taken, PcGamePlayEatItemBox.TryRead, host, guest);
        await guest.SendAsync(taken);
        await FinishedAsync(0, host, guest);

        await EndToldAsync(1, [new SeatOf(host, 0), new SeatOf(guest, 2)], host, guest);
        await GoalAsync(host, 0);
        await GoalAsync(guest, 1);
        await QuietAsync(host, guest);
    }

    [Fact]
    public async Task ClearingAMissionCountsAWinAndItsEnemyKills()
    {
        var rooms = SessionHarness.ShippedRoomOptions();
        rooms.Missions = new Dictionary<ushort, byte> { [0] = 1 };
        var server = new QuestServer([Quest(Trial, new PlayMatchesGoal(1, MustWin: true), new KillGoal(2))], rooms: rooms);
        await using var player = await server.PlayerAsync("Kimi");
        await MissionRoomAsync(player);
        await StartedAsync(player, player);
        await LevelBegunAsync(1, player);
        await FirstTurnAsync(1, 0, player);

        await player.SendAsync(ShotWith(new GameScenarioCommand(100, GameScenarioCommand.DeathType, 100, 0),
            new GameScenarioCommand(101, GameScenarioCommand.EnemyDeathType, 200, 0)));
        await player.SendAsync(Asking(PqGameSessionStartMissionLevel.NoNextLevel));
        await FinishedAsync(0, player);

        await player.ReceiveAsync<PcResultSetReward>(PcResultSetReward.TryRead);
        Assert.Equal(2, (await player.ReceiveAsync<PcGameSessionEndGame>(PcGameSessionEndGame.TryRead)).Result.Slots[0].KillStat);
        await player.ReceiveAsync<PcUpdateExp>(PcUpdateExp.TryRead);
        await player.ReceiveAsync<PcUpdateMoney>(PcUpdateMoney.TryRead);
        await GoalAsync(player, 0);
        await GoalAsync(player, 1, count: 2);
        Assert.Equal(new QcComplete(0, Trial), await player.ReceiveAsync<QcComplete>(QcComplete.TryRead));
        await QuietAsync(player);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALevelReachedByTheSecondCharactersCardGivesItQuestsAndFinishesItsOwn(bool timed)
    {
        var rewards = SessionHarness.ShippedRewardOptions();
        rewards.CardGoldWeight = 0;
        rewards.CardExperienceFloor = 300;
        var server = new QuestServer([Quest(Trial, new ReachLevelGoal(2)), Quest(Next, new PlayMatchesGoal(1)) with { MinimumLevel = 2 }], rewards);
        await using var pair = await server.PlayerAsync("Kimi", "Rong");
        await MissionRoomAsync(pair);
        await StartedAsync(pair, pair);
        await pair.SendAsync(new PcGamePlayGiveUp());
        var offered = await pair.ReceiveAsync<PcResultSetReward>(PcResultSetReward.TryRead);
        Assert.Equal(new GameRewardExp("Exp", pair.CharacterIds[1], 300), offered.Rewards[1]);
        await pair.ReceiveAsync<PcGameSessionEndGame>(PcGameSessionEndGame.TryRead);

        await pair.SendAsync(timed ? new PqResultRandSelect(1) : new PqResultSelectCard(6, 1));

        Assert.Equal(new PrResultSelectCard(timed ? (byte)0 : (byte)6, 1), await pair.ReceiveAsync<PrResultSelectCard>(PrResultSelectCard.TryRead));
        Assert.Equal(new PcUpdateExp(1, 2, 300, 300, 791), await pair.ReceiveAsync<PcUpdateExp>(PcUpdateExp.TryRead));
        var start = await pair.ReceiveAsync<QcStart>(QcStart.TryRead);
        Assert.Equal((1, Next), (start.CharacterSlot, start.QuestId));
        Assert.Equal(new QcObjectiveUpdate(1, Trial, 0, 1, 0, 0), await pair.ReceiveAsync<QcObjectiveUpdate>(QcObjectiveUpdate.TryRead));
        Assert.Equal(new QcComplete(1, Trial), await pair.ReceiveAsync<QcComplete>(QcComplete.TryRead));
        await QuietAsync(pair);
    }

    [Fact]
    public async Task MoreThanAHundredChangedGoalsSendOneListAndOneCompletion()
    {
        var quests = Enumerable.Range(101, 13).Select(id => Quest((uint)id, [.. Enumerable.Repeat(new PlayMatchesGoal(1), 8)])).ToArray();
        var server = new QuestServer(quests);
        await using var host = await server.PlayerAsync("Kimi");
        await using var guest = await server.PlayerAsync("Rong");
        await TeamRoomAsync(host, guest);
        await StartedAsync(host, host, guest);

        await guest.SendAsync(new PcGamePlayGiveUp());

        await EndToldAsync(1, [new SeatOf(host, 0), new SeatOf(guest, 2, GaveUp: true)], host, guest);
        var list = await host.ReceiveAsync<PcUpdateQuestList>(PcUpdateQuestList.TryRead);
        Assert.Equal(0, list.CharacterSlot);
        Assert.Equal(quests.Select(quest => quest.Id), list.Quests.Select(quest => quest.QuestId));
        Assert.Equal(Enumerable.Repeat((ushort)1, 104), list.Quests.SelectMany(quest => quest.Objectives).Select(goal => goal.Count));
        var done = await host.ReceiveAsync<QcComplete>(QcComplete.TryRead);
        Assert.Equal(0, done.CharacterSlot);
        Assert.Contains(done.QuestId, quests.Select(quest => quest.Id));
        await QuietAsync(host, guest);
    }

    private static QuestDefinition Quest(uint id, params QuestGoal[] goals) =>
        new(id, $"Trial {id}", "Finish the trial.") { Goals = goals, Rewards = [new GoldReward(50)] };

    private static async Task GoalAsync(Player player, uint index, ushort count = 1) =>
        Assert.Equal(new QcObjectiveUpdate(0, Trial, index, count, 0, 0), await player.ReceiveAsync<QcObjectiveUpdate>(QcObjectiveUpdate.TryRead));

    private static async Task LastShotAsync(Player host, Player guest)
    {
        await ShotAsync(host, 0, guest);
        await GhostAsync(host, guest);
        await FinishedAsync(0, host, guest);
    }

    private static async Task GhostAsync(Player host, Player guest)
    {
        await guest.SendAsync(new PqGamePlayMakeGhost(2));
        await EveryoneToldAsync(new PcGamePlayMakeGhost(2, MatchRules.StartX, MatchRules.StartY, 0), PcGamePlayMakeGhost.TryRead, host, guest);
    }

    private static PcGamePlayScenario ShotWith(params GameScenarioCommand[] steps) =>
        new(1, 0, new GameScenario(0, 2, [.. steps, new GameScenarioCommand(0, 8, 2000, 0)], [], [], 0, 0, [], 0), 0, 0, Report);

    private static GameScenarioCommandEatItemBox CatchOf(byte slot, ulong box) => new(slot, 0x0B, 100, 0, box, 0x0A01, 0);

    private sealed class QuestServer
    {
        private readonly InMemoryCharacterStore _characters = new();
        private readonly ManualTime _time = new();
        private readonly QuestCatalog _quests;
        private readonly SessionServices _services;

        public QuestServer(IReadOnlyList<QuestDefinition> quests, RewardOptions? rewards = null, RoomOptions? rooms = null)
        {
            rooms ??= SessionHarness.ShippedRoomOptions();
            _quests = new QuestCatalog(quests, SessionHarness.TestItems, rooms);
            Friends = new InMemoryFriendStore(_characters);
            _services = SessionHarness.Services(requireRegistration: false, characterStore: _characters, friendStore: Friends,
                channelOptions: Channels(), roomOptions: rooms, time: _time, random: Chance, rewardOptions: rewards, quests: _quests);
        }

        public ScriptedChance Chance { get; } = new(0);
        public InMemoryFriendStore Friends { get; }

        // Give each character the quests it would have received on entering the lobby.
        public async Task<Player> PlayerAsync(params string[] names)
        {
            var player = await ArriveAsync(_services, ChannelId, names);
            foreach (var characterId in player.CharacterIds)
            {
                await QuestsAsync(characterId);
            }

            return player;
        }

        public async Task<CharacterQuests> QuestsAsync(uint characterId) =>
            (await _characters.GiveDueAsync(characterId, _quests, new ClientClock(_time), _time.GetUtcNow(), Cancel))!;
    }
}
