using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Inventories;
using OpenTaan.GameServer.Quests;
using OpenTaan.GameServer.Rooms;
using OpenTaan.Protocol;
using OpenTaan.Protocol.Accounts;
using OpenTaan.Protocol.Quests;
using OpenTaan.Protocol.Rooms;

namespace OpenTaan.Tests.GameServer;

/// <summary>A character's quests as its client is sent them. Every quest is invented.</summary>
public sealed class ClientQuestsTests
{
    private static readonly ItemTable Items = new([new ItemDefinition(701, ItemType.Rename)]);

    private static readonly RoomOptions Rooms = new() { MapsByChannelMode = new Dictionary<byte, IReadOnlyList<ushort>> { [6] = [17, 202] } };

    [Fact]
    public void EachKindOfGoalIsSentAsTheClientsOwnAndAllAreUnderWay()
    {
        QuestGoal[] first =
        [
            new PlayMatchesGoal(11), new PlayMatchesGoal(12, true, GameMode.Items, 3), new PlayMapGoal(202, 13, true), new PlayWeaponGoal(9, 14),
            new PlayWithFriendGoal(15), new CatchItemBoxesGoal(ItemBoxCatch.Shot, 16), new KillGoal(17), new EarnGuildPointsGoal(18),
        ];
        var counts = Enumerable.Range(0, 8).ToDictionary(goal => (byte)goal, goal => (ushort)(goal + 1));

        Assert.Equal(
            [
                new QOjtParamGameType(0, 0, 1, 11, 0, false, 100, 0), new QOjtParamGameType(0, 0, 2, 12, 0, true, 0, 3),
                new QOjtParamGameMap(0, 0, 3, 13, 0, true, 202), new QOjtParamGameWeapon(0, 0, 4, 14, 0, false, 9),
                new QOjtParamFriend(0, 0, 5, 15, 0, PlayWithCondition.Friend, 0), new QOjtParamEatItemBox(0, 0, 6, 16, 0, ItemBoxCatch.Shot),
                new QOjtParamKillEnemy(0, 0, 7, 17, 0), new QOjtParamGuildPoint(0, 0, 8, 18, 0),
            ],
            ObjectivesOf(level: 1, counts, first));
        Assert.Equal([new QOjtParamEmotion(0, 0, 0, 2, 0, 0, QuestEmotion.Love, 4)], ObjectivesOf(1, [], new ShowEmotionGoal(QuestEmotion.Love, 4, 2)));
    }

    [Fact]
    public void ALevelIsShownReachedByTheCharactersOwnLevelAndACountNeverPastItsTarget()
    {
        var counts = new Dictionary<byte, ushort> { [0] = 1, [1] = 900 };

        Assert.Equal([new QOjtParamAchieveLevel(0, 0, 0, 1, 0, 5), new QOjtParamKillEnemy(0, 0, 3, 3, 0)], ObjectivesOf(4, counts, new ReachLevelGoal(5), new KillGoal(3)));
        Assert.Equal([new QOjtParamAchieveLevel(0, 0, 1, 1, 0, 5)], ObjectivesOf(5, [], new ReachLevelGoal(5)));
    }

    [Fact]
    public void EachKindOfRewardIsSentAsTheClientsOwnToEitherGender()
    {
        var quest = Quest(3) with
        {
            Rewards = [new ExperienceReward(21), new GoldReward(22), new LevelExperienceReward(23)],
            Choices = [new ItemReward(701, 6, Days: 30), new GoldReward(24)],
        };

        var info = InfoOf(quest);

        Assert.Equal(
            [
                new QuestReward(QuestRewardKind.Experience, 21, 0, GameDateTime.Never, Gender.Unspecified),
                new QuestReward(QuestRewardKind.Gold, 22, 0, GameDateTime.Never, Gender.Unspecified),
                new QuestReward(QuestRewardKind.LevelExperience, 23, 0, GameDateTime.Never, Gender.Unspecified),
            ],
            info.Rewards);
        Assert.Equal(
            [
                new QuestReward(QuestRewardKind.Item, 701, 6, GameDateTime.Never, Gender.Unspecified),
                new QuestReward(QuestRewardKind.Gold, 24, 0, GameDateTime.Never, Gender.Unspecified),
            ],
            info.Choices);
    }

    [Fact]
    public void AQuestCarriesItsTextsAndItsPlaceAndADailyOneIsListedAheadOfTheOthers()
    {
        var once = ClientQuests.InfoOf(Quest(3), 7, StoredQuest.Given(3, DateTimeOffset.UnixEpoch), level: 1);
        var daily = InfoOf(Quest(4) with { Daily = true });

        Assert.Equal((3u, "Quest 3", "Do 3.", 7), (once.QuestId, once.Title, once.Description, once.Order));
        Assert.Equal((false, 0u, 0, 0), (once.IsEvent, once.Field1C, once.Field20, once.CurrentStep));
        Assert.Equal(QuestInfo.DailySortGroup, daily.SortGroup);
        Assert.True(once.SortGroup > daily.SortGroup);

        // The client hides the button to drop a quest of group 2.
        Assert.NotEqual(2, once.SortGroup);
    }

    [Fact]
    public void TheListHoldsTheQuestsTheCharacterHasAndTheIdsOfThoseItClaimedInTheFilesOrder()
    {
        var catalog = new QuestCatalog([Quest(9), Quest(3), Quest(4), Quest(5), Quest(6), Quest(7)], Items, Rooms);
        var character = new CharacterQuests(1,
        [
            Had(3, QuestState.Active), Had(4, QuestState.Claimed), Had(5, QuestState.Dropped), Had(7, QuestState.Claimed), Had(9, QuestState.Active),

            // Taken out of the file since.
            Had(80, QuestState.Active), Had(81, QuestState.Claimed),
        ]);

        var list = ClientQuests.ListOf(1, catalog, character);

        Assert.Equal(1, list.CharacterSlot);
        Assert.Equal([(9u, 0), (3u, 1)], list.Quests.Select(quest => (quest.QuestId, (int)quest.Order)));
        Assert.Equal([4u, 7u], list.CompletedQuestIds);
    }

    [Fact]
    public void ACountForAGoalTheFileNoLongerHasIsLeftOut()
    {
        Assert.Equal([new QOjtParamKillEnemy(0, 0, 0, 3, 0)], ObjectivesOf(1, new Dictionary<byte, ushort> { [1] = 2, [7] = 5 }, new KillGoal(3)));
    }

    [Fact]
    public void AQuestGivenSinceTheListWasSentIsSentWithItsPlaceInTheFile()
    {
        var catalog = new QuestCatalog([Quest(9), Quest(3) with { Goals = [new ReachLevelGoal(4)] }, Quest(4)], Items, Rooms);

        var start = ClientQuests.StartOf(1, catalog, StoredQuest.Given(3, DateTimeOffset.UnixEpoch), level: 4);

        Assert.Equal((1, 3u, 3u, 1), (start.CharacterSlot, start.QuestId, start.Quest.QuestId, start.Quest.Order));
        Assert.Equal([new QOjtParamAchieveLevel(0, 0, 1, 1, 0, 4)], start.Quest.Objectives);
    }

    [Fact]
    public void ARiseTellsOfEachLevelJustReachedAndOfEachQuestThatFinishesWithIt()
    {
        QuestGoal[][] goals =
        [
            [new ReachLevelGoal(3)],
            [new KillGoal(3), new ReachLevelGoal(4)],
            [new KillGoal(3), new ReachLevelGoal(5)],
            [new ReachLevelGoal(2)],
            [new ReachLevelGoal(6)],
            [new KillGoal(3)],
            [new ReachLevelGoal(5)],
            [new ReachLevelGoal(5)],
        ];
        var catalog = new QuestCatalog([.. goals.Select((asked, index) => Quest((uint)(11 + index)) with { Goals = asked })], Items, Rooms);
        var given = Had(17, QuestState.Active);
        var character = new CharacterQuests(5,
        [
            Had(11, QuestState.Active), Had(12, QuestState.Active), Had(13, QuestState.Active) with { Counts = new Dictionary<byte, ushort> { [0] = 3 } },
            Had(14, QuestState.Active), Had(15, QuestState.Active), Had(16, QuestState.Active), given, Had(18, QuestState.Claimed),

            // Taken out of the file since.
            Had(80, QuestState.Active),
        ])
        {
            Given = [given],
        };

        // From level 2 to 5: 12 still lacks its kills, 14 was reached before and 15 is not yet.
        var news = ClientQuests.NewsOf(1, catalog, new QuestGains(character, 2, []));
        Assert.Equal(17u, Assert.IsType<QcStart>(news[0]).QuestId);
        Assert.Equal(
            [
                new QcObjectiveUpdate(1, 11, 0, 1, 0, 0),
                new QcObjectiveUpdate(1, 12, 1, 1, 0, 0),
                new QcObjectiveUpdate(1, 13, 1, 1, 0, 0),
                new QcComplete(1, 17), new QcComplete(1, 11), new QcComplete(1, 13),
            ],
            news.Skip(1));
        Assert.Empty(ClientQuests.NewsOf(1, catalog, new QuestGains(character with { Given = [] }, 5, [])));
    }

    [Fact]
    public void AQuestFinishedByBothItsCountAndItsLevelIsToldOnceAndNeverAgain()
    {
        var catalog = new QuestCatalog([Quest(3) with { Goals = [new KillGoal(3), new ReachLevelGoal(2)] }], Items, Rooms);
        var quest = Had(3, QuestState.Active) with { Counts = new Dictionary<byte, ushort> { [0] = 3 } };
        var character = new CharacterQuests(2, [quest]);

        Assert.Equal(
            [new QcObjectiveUpdate(1, 3, 0, 3, 0, 0), new QcObjectiveUpdate(1, 3, 1, 1, 0, 0), new QcComplete(1, 3)],
            ClientQuests.NewsOf(1, catalog, new QuestGains(character, 1, [new GoalChange(3, 0, 3)])));
        Assert.Empty(ClientQuests.NewsOf(1, catalog, new QuestGains(character, 2, [])));

        // On a retry the list is known, but when the quest finished is not.
        var retry = ClientQuests.NewsOf(1, catalog, QuestGains.Retry(2, [quest]));
        var list = Assert.IsType<PcUpdateQuestList>(Assert.Single(retry));
        Assert.Equal(1, list.CharacterSlot);
        Assert.Equal([(ushort)3, 1], Assert.Single(list.Quests).Objectives.Select(goal => goal.Count));
    }

    [Fact]
    public void AStartThatWouldTakeTheNewsPastAHundredPacketsSendsTheListAndOneCompletionInstead()
    {
        var catalog = new QuestCatalog([.. Enumerable.Range(101, 51).Select(id => Quest((uint)id))], Items, Rooms);
        var done = catalog.Quests.Take(50).Select(definition => Had(definition.Id, QuestState.Active) with
        {
            Counts = new Dictionary<byte, ushort> { [0] = 3 },
        }).ToArray();
        var changed = done.Select(quest => new GoalChange(quest.QuestId, 0, 3)).ToArray();
        var hundred = ClientQuests.NewsOf(0, catalog, new QuestGains(new CharacterQuests(1, done), 1, changed));

        Assert.Equal(100, hundred.Count);
        Assert.All(hundred.Take(50), packet => Assert.IsType<QcObjectiveUpdate>(packet));
        Assert.All(hundred.Skip(50), packet => Assert.IsType<QcComplete>(packet));

        var given = Had(151, QuestState.Active);
        var character = new CharacterQuests(1, [.. done, given]) { Given = [given] };
        var news = ClientQuests.NewsOf(0, catalog, new QuestGains(character, 1, changed));
        Assert.Collection(news,
            packet => Assert.Equal(51, Assert.IsType<PcUpdateQuestList>(packet).Quests.Count),
            packet => Assert.Equal(new QcComplete(0, 101), packet));
    }

    private static QuestDefinition Quest(uint id) => new(id, $"Quest {id}", $"Do {id}.") { Goals = [new KillGoal(3)], Rewards = [new GoldReward(5)] };

    private static StoredQuest Had(uint questId, QuestState state) =>
        StoredQuest.Given(questId, DateTimeOffset.UnixEpoch) with { State = state, EndedAt = state == QuestState.Active ? null : DateTimeOffset.UnixEpoch };

    private static QuestInfo InfoOf(QuestDefinition quest) => ClientQuests.InfoOf(quest, 0, StoredQuest.Given(quest.Id, DateTimeOffset.UnixEpoch), level: 1);

    private static IReadOnlyList<QuestObjective> ObjectivesOf(ushort level, Dictionary<byte, ushort> counts, params QuestGoal[] goals) =>
        ClientQuests.InfoOf(Quest(3) with { Goals = goals }, 0, StoredQuest.Given(3, DateTimeOffset.UnixEpoch) with { Counts = counts }, level).Objectives;
}
