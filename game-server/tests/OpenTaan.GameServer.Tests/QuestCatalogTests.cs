using System.Buffers;
using System.Text;
using Microsoft.Extensions.Configuration;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Inventories;
using OpenTaan.GameServer.Quests;
using OpenTaan.GameServer.Rooms;
using OpenTaan.Protocol;
using OpenTaan.Protocol.Accounts;
using OpenTaan.Protocol.Quests;
using OpenTaan.Protocol.Rooms;
using OpenTaan.Transport;

namespace OpenTaan.Tests.GameServer;

/// <summary>Reading a host's quests, checking them and fitting the whole list in one packet.</summary>
public sealed class QuestCatalogTests : IDisposable
{
    private const string FileName = "tasks.json";

    private const string Example = """
        {
          // One quest can wait for another listed later.
          "quests": [
            {
              "id": 81, "title": "Về đích", "description": "Win once.",
              "after": 75, "minimumLevel": 3,
              "goals": [
                { "times": 2, "mode": "captainNoItems", "teamSize": 4, "mustWin": true, "kind": "playMatches" },
                { "kind": "playMap", "map": 17, "times": 3 },
                { "kind": "playWeapon", "weapon": 9, "times": 4, "mustWin": true },
                { "kind": "playWithFriend", "times": 5 },
                { "kind": "catchItemBoxes", "by": "shot", "times": 6 },
                { "kind": "kill", "times": 7 },
                { "kind": "earnGuildPoints", "points": 8 },
                { "kind": "reachLevel", "level": 9 },
              ],
              "rewards": [ { "kind": "experience", "amount": 23 }, { "amount": 31, "kind": "levelExperience" } ],
              "choices": [ { "kind": "item", "itemId": 701 }, { "itemId": 702, "days": 4, "quantity": 7, "kind": "item" } ]
            },
            {
              "id": 75, "title": "Ready", "description": "Play together.",
              "goals": [
                { "kind": "showEmotion", "emotion": "love", "players": 3, "times": 2 },
                { "kind": "playMatches", "times": 1 },
                { "kind": "catchItemBoxes", "by": "ghost", "times": 3 },
                { "kind": "playWeapon", "weapon": 0, "times": 4 },
                { "kind": "playMap", "map": 200, "times": 5, "mustWin": true }
              ],
              "rewards": [ { "kind": "gold", "amount": 43 } ],
            },
          ],
        }
        """;

    private static readonly ItemTable Items = new(
    [
        new ItemDefinition(701, ItemType.Rename), new ItemDefinition(702, ItemType.SoulPoints),
        new ItemDefinition(704, ItemType.Clothes), new ItemDefinition(705, ItemType.BingoMaterial),
    ]);

    private static readonly RoomOptions Rooms = new()
    {
        MapsByChannelMode = new Dictionary<byte, IReadOnlyList<ushort>> { [3] = [17], [6] = [200, 204] },
        RandomMapExtras = [42],
    };

    private static readonly QuestDefinition Quest = new(31, "First", "Play once.")
    {
        Goals = [new PlayMatchesGoal(1)],
        Rewards = [new GoldReward(1)],
    };

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("quests-");

    [Fact]
    public void TheShippedQuestsLoadInOrderWithoutAnItemTable()
    {
        var settings = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json"), optional: false)
            .Build();
        var catalog = Load(settings, AppContext.BaseDirectory, ItemTable.None, out var found, out var problem);

        Assert.Null(problem);
        Assert.Equal(Path.Combine(AppContext.BaseDirectory, "quests.json"), found);
        Assert.Equal(13, catalog!.Count);
        Assert.Equal([200u, 201, 202, 203, 101, 102, 103, 104, 105, 106, 107, 108, 109], catalog.Quests.Select(quest => quest.Id));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void WithoutAFileThereAreNoQuests(string? file)
    {
        var catalog = Load(Settings(file), _root.FullName, ItemTable.None, out var found, out var problem);

        Assert.Same(QuestCatalog.None, catalog);
        Assert.Equal((0, null, null), (catalog!.Count, found, problem));
        Assert.Empty(catalog.Quests);
        Assert.Null(catalog.Find(31));
    }

    [Fact]
    public void AMissingFileIsRefusedNamingTheSettingAndWhereItWasLookedFor()
    {
        Assert.Null(Load(Settings(FileName), _root.FullName, Items, out var found, out var problem));
        Assert.Null(found);
        Assert.StartsWith($"Quests:File names {FileName}", problem, StringComparison.Ordinal);
        Assert.Contains(_root.FullName, problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("""{ "quests": [] }""")]
    public void AFileThatCannotBeReadOrUsedIsRefusedNamingIt(string contents)
    {
        var path = Path.Combine(_root.FullName, FileName);
        File.WriteAllText(path, contents);

        Assert.Null(Load(Settings(FileName), _root.FullName, Items, out var found, out var problem));
        Assert.Equal(path, found);
        Assert.StartsWith($"The quests in {path} cannot be used", problem, StringComparison.Ordinal);
    }

    [Fact]
    public void AFileAboveTheContentRootGivesEveryKindOfGoalAndRewardInOrder()
    {
        var path = Path.Combine(_root.FullName, FileName);
        File.WriteAllText(path, Example, Encoding.UTF8);
        var folder = _root.CreateSubdirectory("bin");
        var catalog = Load(Settings(FileName), folder.FullName, Items, out var found, out var problem);

        Assert.Null(problem);
        Assert.Equal(path, found);
        Assert.Equal([81u, 75], catalog!.Quests.Select(quest => quest.Id));
        Assert.Null(catalog.Find(82));
        var first = catalog.Find(81)!;
        Assert.Equal(("Về đích", "Win once."), (first.Title, first.Description));
        Assert.Equal(75u, first.After);
        Assert.Equal(3, first.MinimumLevel);
        Assert.Equal(
            [
                new PlayMatchesGoal(2, true, GameMode.CaptainNoItems, 4), new PlayMapGoal(17, 3, false),
                new PlayWeaponGoal(9, 4, true), new PlayWithFriendGoal(5), new CatchItemBoxesGoal(ItemBoxCatch.Shot, 6),
                new KillGoal(7), new EarnGuildPointsGoal(8), new ReachLevelGoal(9),
            ],
            first.Goals);
        Assert.Equal([new ExperienceReward(23), new LevelExperienceReward(31)], first.Rewards);
        Assert.Equal([new ItemReward(701, 1, null), new ItemReward(702, 7, 4)], first.Choices);

        var next = catalog.Find(75)!;
        Assert.False(next.Daily);
        Assert.Null(next.After);
        Assert.Equal(1, next.MinimumLevel);
        Assert.Empty(next.Choices);
        Assert.Equal(
            [
                new ShowEmotionGoal(QuestEmotion.Love, 3, 2), new PlayMatchesGoal(1, false, null, null),
                new CatchItemBoxesGoal(ItemBoxCatch.Ghost, 3), new PlayWeaponGoal(0, 4, false), new PlayMapGoal(200, 5, true),
            ],
            next.Goals);
        Assert.Equal([new GoldReward(43)], next.Rewards);
    }

    [Fact]
    public void ACheckInCanLeaveOutGoalsAndGiveOnlyAChoice()
    {
        var problem = QuestsJson.TryRead("""
            { "quests": [ {
                "id": 5, "title": "Here", "description": "Check in.", "daily": true,
                "choices": [ { "kind": "gold", "amount": 2 }, { "kind": "experience", "amount": 3 } ]
            } ] }
            """u8, out var quests);

        Assert.Null(problem);
        var checkIn = Assert.Single(new QuestCatalog(quests, ItemTable.None, Rooms).Quests);
        Assert.True(checkIn.Daily);
        Assert.Empty(checkIn.Goals);
        Assert.Empty(checkIn.Rewards);
        Assert.Equal([new GoldReward(2), new ExperienceReward(3)], checkIn.Choices);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{ "quests": null }""")]
    [InlineData("""{ "quests": [null] }""")]
    [InlineData("""{ "quests": [], "quests": [] }""")]
    [InlineData("""{ "quests": [], "other": 1 }""")]
    [InlineData("""{ "Quests": [] }""")]
    [InlineData("""{ "quests": [ { "id": 9, "title": "Yes" } ] }""")]
    [InlineData("""{ "quests": [ { "title": "Yes", "description": "Go" } ] }""")]
    [InlineData("""{ "quests": [ { "id": 9, "description": "Go" } ] }""")]
    public void AFileWithTheWrongShapeIsRefused(string contents)
    {
        var problem = QuestsJson.TryRead(Encoding.UTF8.GetBytes(contents), out var quests);

        Assert.NotNull(problem);
        Assert.Empty(quests);
    }

    [Theory]
    [InlineData(""" "unknown": true """)]
    [InlineData(""" "id": 9 """)]
    [InlineData(""" "after": null """)]
    [InlineData(""" "daily": null """)]
    [InlineData(""" "goals": null """)]
    [InlineData(""" "rewards": null """)]
    [InlineData(""" "choices": null """)]
    [InlineData(""" "goals": [null] """)]
    [InlineData(""" "rewards": [null] """)]
    [InlineData(""" "choices": [null] """)]
    [InlineData(""" "goals": [{ "kind": "playMatches", "times": 1, "mode": null }] """)]
    [InlineData(""" "goals": [{ "kind": "playMatches", "times": 1, "teamSize": null }] """)]
    [InlineData(""" "rewards": [{ "kind": "item", "itemId": 5, "days": null }] """)]
    [InlineData(""" "goals": [{ "times": 1 }] """)]
    [InlineData(""" "goals": [{ "kind": "jump", "times": 1 }] """)]
    [InlineData(""" "goals": [{ "kind": "kill", "kind": "kill", "times": 1 }] """)]
    [InlineData(""" "goals": [{ "kind": "kill", "times": 1, "times": 2 }] """)]
    [InlineData(""" "goals": [{ "kind": "playMap", "times": 1 }] """)]
    [InlineData(""" "goals": [{ "kind": "kill", "times": 1, "map": 3 }] """)]
    [InlineData(""" "goals": [{ "kind": "playMatches", "times": 1, "mode": 1 }] """)]
    [InlineData(""" "goals": [{ "kind": "playMatches", "times": 1, "mode": "1" }] """)]
    [InlineData(""" "goals": [{ "kind": "playMatches", "times": 1, "mode": "NoItems" }] """)]
    [InlineData(""" "goals": [{ "kind": "playMatches", "times": 1, "mode": "items, noItems" }] """)]
    [InlineData(""" "goals": [{ "kind": "showEmotion", "players": 3, "times": 1, "emotion": 20 }] """)]
    [InlineData(""" "goals": [{ "kind": "showEmotion", "players": 3, "times": 1, "emotion": "wave" }] """)]
    [InlineData(""" "goals": [{ "kind": "catchItemBoxes", "by": 0, "times": 1 }] """)]
    [InlineData(""" "goals": [{ "kind": "catchItemBoxes", "by": "cardGame", "times": 1 }] """)]
    [InlineData(""" "rewards": [{ "amount": 2 }] """)]
    [InlineData(""" "rewards": [{ "kind": "silver", "amount": 2 }] """)]
    [InlineData(""" "rewards": [{ "kind": "gold" }] """)]
    [InlineData(""" "rewards": [{ "kind": "gold", "amount": 1, "quantity": 1 }] """)]
    [InlineData(""" "choices": [{ "kind": "gold", "amount": 4, "amount": 4 }] """)]
    public void ABadMemberIsRefusedSayingWhereAndLeavingNoPartialList(string member)
    {
        var json = $$"""
            { "quests": [
              { "id": 8, "title": "First", "description": "Hello" },
              { "id": 9, "title": "Second", "description": "Bye", {{member}} }
            ] }
            """;
        var problem = QuestsJson.TryRead(Encoding.UTF8.GetBytes(json), out var quests);

        Assert.NotNull(problem);
        Assert.Matches(@"^Line 3( \(\$\.quests\[1\].*\))?: .+", problem);
        Assert.Empty(quests);
    }

    [Theory]
    [InlineData(""" "daily": ! """, "Line 5: ")]
    [InlineData(""" "daily": "yes" """, "Line 5 ($.quests[0].daily): ")]
    [InlineData(""" "colour": 1 """, "Line 5 ($.quests[0].colour): ")]
    [InlineData(""" "goals": [{ "kind": "jump" }] """, "Line 5 ($.quests[0].goals[0]): ")]
    [InlineData(""" "goals": [{ "times": 1 }] """, "Line 5 ($.quests[0].goals[0]): ")]
    [InlineData(""" "rewards": [{ "amount": 1 }] """, "Line 5 ($.quests[0].rewards[0]): ")]
    [InlineData(""" "choices": [null] """, "Line 5: ")]
    public void ARefusalGivesTheLineInTheEditorAndThePathWhenKnown(string member, string location)
    {
        var json = $$"""
            {
              "quests": [
                {
                  "id": 8, "title": "Hello", "description": "Play once.",
                  {{member}}
                }
              ]
            }
            """;

        var problem = QuestsJson.TryRead(Encoding.UTF8.GetBytes(json), out _);

        Assert.StartsWith(location, problem, StringComparison.Ordinal);
        Assert.DoesNotContain("LineNumber", problem, StringComparison.Ordinal);
        Assert.DoesNotContain("BytePositionInLine", problem, StringComparison.Ordinal);
    }

    [Fact]
    public void TheFileMustHaveAtLeastOneQuestAndNoMoreThanFitInTheList()
    {
        Assert.Throws<ArgumentException>(() => new QuestCatalog([], Items, Rooms));
        var quests = Enumerable.Range(700, QuestCatalog.MaxQuests).Select(id => Quest with { Id = (uint)id }).ToArray();

        Assert.Equal(64, new QuestCatalog(quests, Items, Rooms).Count);
        Assert.Throws<ArgumentException>(() => new QuestCatalog([.. quests, Quest], Items, Rooms));
    }

    [Fact]
    public void TwoQuestsCannotHaveTheSameId()
    {
        var refusal = Assert.Throws<ArgumentException>(() => new QuestCatalog([Quest, Quest with { Title = "Again" }], Items, Rooms));

        Assert.Contains($"Quest {Quest.Id}", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("twice", refusal.Message, StringComparison.Ordinal);
    }

    public static TheoryData<string, QuestDefinition> InvalidQuests() => new()
    {
        { "positive id", Quest with { Id = 0 } },
        { "other than 10", Quest with { Id = 10 } },
        { "title", Quest with { Title = " \t" } },
        { "title", Quest with { Title = new string('a', 41) } },
        { "control characters", Quest with { Title = "One\nTwo" } },
        { "control characters", Quest with { Title = "One\rTwo" } },
        { "control characters", Quest with { Title = "One\tTwo" } },
        { "description", Quest with { Description = "" } },
        { "description", Quest with { Description = new string('b', 201) } },
        { "control characters", Quest with { Description = "Play\tonce." } },
        { "control characters", Quest with { Description = "Play\0once." } },
        { "goals", Quest with { Goals = [.. Enumerable.Repeat(new KillGoal(1), QuestCatalog.MaxGoals + 1)] } },
        { "rewards", Quest with { Rewards = [.. Enumerable.Repeat(new GoldReward(1), QuestCatalog.MaxRewards + 1)] } },
        { "choices", Quest with { Choices = [.. Enumerable.Repeat(new GoldReward(1), QuestCatalog.MaxRewards + 1)] } },
        { "daily", Quest with { Goals = [] } },
        { "reward", Quest with { Rewards = [] } },
        { "at least two choices", Quest with { Choices = [new ExperienceReward(7)] } },
        { "cannot wait for itself", Quest with { After = Quest.Id } },
        { "Quest 45 is missing", Quest with { After = 45 } },
        { "minimumLevel", Quest with { MinimumLevel = 0 } },
        { "minimumLevel", Quest with { MinimumLevel = LevelTable.LastLevel + 1 } },
        { "reachLevel", WithGoal(new ReachLevelGoal(0)) },
        { "reachLevel", WithGoal(new ReachLevelGoal(LevelTable.LastLevel + 1)) },
        { "times", WithGoal(new PlayMatchesGoal(0)) },
        { "times", WithGoal(new PlayMapGoal(17, 0)) },
        { "times", WithGoal(new PlayWeaponGoal(1, 0)) },
        { "times", WithGoal(new PlayWithFriendGoal(0)) },
        { "times", WithGoal(new CatchItemBoxesGoal(ItemBoxCatch.Ghost, 0)) },
        { "times", WithGoal(new KillGoal(0)) },
        { "times", WithGoal(new ShowEmotionGoal(QuestEmotion.Cry, 2, 0)) },
        { "points", WithGoal(new EarnGuildPointsGoal(0)) },
        { "players", WithGoal(new ShowEmotionGoal(QuestEmotion.Love, 1, 1)) },
        { "players", WithGoal(new ShowEmotionGoal(QuestEmotion.Love, GameSlotInfo.SlotCount + 1, 1)) },
        { "teamSize", WithGoal(new PlayMatchesGoal(1, TeamSize: 0)) },
        { "teamSize", WithGoal(new PlayMatchesGoal(1, TeamSize: (GameSlotInfo.SlotCount / 2) + 1)) },
        { "mode", WithGoal(new PlayMatchesGoal(1, Mode: (GameMode)88)) },
        { "emotion", WithGoal(new ShowEmotionGoal((QuestEmotion)99, 2, 1)) },
        { "ghost or shot", WithGoal(new CatchItemBoxesGoal(ItemBoxCatch.CardGame, 1)) },
        { "Rooms:MapsByChannelMode", WithGoal(new PlayMapGoal(42, 1)) },
        { "Rooms:MapsByChannelMode", WithGoal(new PlayMapGoal(201, 1)) },
        { "map 204 is past 203", WithGoal(new PlayMapGoal(204, 1)) },
        { "one emotion", Quest with { Goals = [new ShowEmotionGoal(QuestEmotion.Cry, 2, 1), new ShowEmotionGoal(QuestEmotion.Smile, 2, 1)] } },
        { "one level", Quest with { Goals = [new ReachLevelGoal(3), new KillGoal(1), new ReachLevelGoal(5)] } },
        { "weapon", WithGoal(new PlayWeaponGoal(12, 1)) },
        { "amount", Quest with { Rewards = [new ExperienceReward(0)] } },
        { "amount", Quest with { Rewards = [new GoldReward(QuestCatalog.MaxAmount + 1)] } },
        { "amount", Quest with { Choices = [new GoldReward(1), new LevelExperienceReward(0)] } },
        { "item 703", Quest with { Choices = [new GoldReward(1), new ItemReward(703)] } },
        { "quantity", Quest with { Rewards = [new ItemReward(701, 0)] } },
        { "quantity", Quest with { Rewards = [new ItemReward(701, QuestCatalog.MaxQuantity + 1)] } },
        { "days", Quest with { Rewards = [new ItemReward(701, Days: 0)] } },
        { "quantity must be 1, as item 704", Quest with { Rewards = [new ItemReward(704, 2)] } },
        { "days must be left out, as item 705", Quest with { Choices = [new GoldReward(1), new ItemReward(705, 3, Days: 7)] } },
    };

    [Theory]
    [MemberData(nameof(InvalidQuests), DisableDiscoveryEnumeration = true)]
    public void ARefusalNamesTheQuestAndSaysWhy(string reason, QuestDefinition quest)
    {
        ArgumentNullException.ThrowIfNull(quest);
        var refusal = Assert.Throws<ArgumentException>(() => new QuestCatalog([quest], Items, Rooms));

        Assert.Contains($"Quest {quest.Id}", refusal.Message, StringComparison.Ordinal);
        Assert.Contains(reason, refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ADescriptionMayHoldLineBreaks()
    {
        var quest = Quest with { Description = "First\nSecond\r\nThird\rLast" };
        var catalog = new QuestCatalog([quest], Items, Rooms);

        Assert.Equal(quest.Description, Assert.Single(catalog.Quests).Description);
    }

    [Fact]
    public void AnItemRewardNeedsAnItemTable()
    {
        var quest = Quest with { Rewards = [new ItemReward(701)] };
        var refusal = Assert.Throws<ArgumentException>(() => new QuestCatalog([quest], ItemTable.None, Rooms));

        Assert.Contains($"Quest {quest.Id}", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("Items:DefinitionsFile", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AQuestCannotWaitForADailyQuest()
    {
        var daily = Quest with { Id = 77, Daily = true };
        var refusal = Assert.Throws<ArgumentException>(() => new QuestCatalog([Quest with { After = daily.Id }, daily], Items, Rooms));

        Assert.Contains($"Quest {Quest.Id}", refusal.Message, StringComparison.Ordinal);
        Assert.Contains($"daily quest {daily.Id}", refusal.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(31u, 34u)]
    [InlineData(34u, 31u)]
    public void TwoQuestsCannotWaitForEachOtherInEitherOrder(uint firstId, uint secondId)
    {
        var first = Quest with { Id = firstId, After = secondId };
        var second = Quest with { Id = secondId, After = firstId };

        var refusal = Assert.Throws<ArgumentException>(() => new QuestCatalog([first, second], Items, Rooms));

        Assert.Matches($@"\bQuest ({firstId}|{secondId})\b", refusal.Message);
        Assert.Contains("in a circle", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AChainMayBranchButCannotLoopBackToAnEarlierQuest()
    {
        var second = Quest with { Id = 34, After = Quest.Id };
        var third = Quest with { Id = 35, After = second.Id };
        var branch = Quest with { Id = 36, After = second.Id };

        Assert.Equal(4, new QuestCatalog([branch, second, third, Quest], Items, Rooms).Count);
        var refusal = Assert.Throws<ArgumentException>(() => new QuestCatalog([branch, second, third, Quest with { After = third.Id }], Items, Rooms));
        Assert.Contains("in a circle", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheBoundsOnLevelsGoalsAndRewardsAreInclusive()
    {
        var first = Quest with
        {
            Id = 1,
            Title = "A",
            Description = "B",
            MinimumLevel = 1,
            Goals =
            [
                new ReachLevelGoal(1), new PlayMatchesGoal(1, TeamSize: 1), new PlayMatchesGoal(1, TeamSize: 4),
                new ShowEmotionGoal(QuestEmotion.Tell, 2, 1),
                new PlayWeaponGoal(0, 1), new PlayWeaponGoal(11, 1), new EarnGuildPointsGoal(1),
            ],
            Rewards =
            [
                new GoldReward(1), new GoldReward(10_000_000), new ExperienceReward(1), new ExperienceReward(10_000_000),
                new LevelExperienceReward(1), new LevelExperienceReward(10_000_000), new ItemReward(701, 1, 1), new ItemReward(702, 32767),
            ],
        };
        var last = first with
        {
            Id = uint.MaxValue,
            Title = new string('a', 40),
            Description = new string('b', 200),
            MinimumLevel = LevelTable.LastLevel,
            Goals = [new ReachLevelGoal(LevelTable.LastLevel), new KillGoal(ushort.MaxValue), new EarnGuildPointsGoal(ushort.MaxValue),
                new ShowEmotionGoal(QuestEmotion.Think, GameSlotInfo.SlotCount, 1)],
            Rewards = [],
            Choices = first.Rewards,
        };

        var catalog = new QuestCatalog([first, last], Items, Rooms);

        Assert.Equal([1u, uint.MaxValue], catalog.Quests.Select(quest => quest.Id));
    }

    [Fact]
    public void TheLargestQuestListFitsInOneEncryptedPacketEvenWithEveryQuestAlsoCompleted()
    {
        var reward = new QuestReward(QuestRewardKind.Item, 701, QuestCatalog.MaxQuantity, GameDateTime.Never, Gender.Unspecified);
        var rewards = Enumerable.Repeat(reward, QuestCatalog.MaxRewards).ToArray();
        // The emotion and friend objectives tie for the most bytes after their common fields.
        var emotion = new QOjtParamEmotion(0, 0, 0, ushort.MaxValue, 0, 0, QuestEmotion.Smile, GameSlotInfo.SlotCount);
        var goals = Enumerable.Repeat<QuestObjective>(emotion, QuestCatalog.MaxGoals).ToArray();
        var title = new string('a', QuestCatalog.MaxTitleLength);
        var description = new string('b', QuestCatalog.MaxDescriptionLength);
        var ids = Enumerable.Range(700, QuestCatalog.MaxQuests).Select(id => (uint)id).ToArray();
        var quests = ids.Select((id, order) => new QuestInfo(
            id, title, QuestInfo.DailySortGroup, false, description, (ushort)order, 0, 0, rewards, rewards, goals, 0)).ToArray();
        var body = new ArrayBufferWriter<byte>();

        new PcUpdateQuestList(0, quests, ids).Write(body);

        Assert.InRange(body.WrittenCount, 1, TransportLimits.MaxEncryptedBody);
    }

    [Fact]
    public void TheLargestLevelRewardStillFitsTheSignedNumberTheClientPrintsWhenDoubled()
    {
        var atLevelCap = QuestCatalog.MaxAmount * Math.Pow(1.05, 71 - 2);

        Assert.InRange(2 * atLevelCap, 1d, int.MaxValue);
    }

    public void Dispose() => _root.Delete(recursive: true);

    private static QuestDefinition WithGoal(QuestGoal goal) => Quest with { Goals = [goal] };

    private static IConfiguration Settings(string? file)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Rooms:MapsByChannelMode:3:0"] = "17",
            ["Rooms:MapsByChannelMode:6:0"] = "200",
        };
        if (file is not null)
        {
            settings["Quests:File"] = file;
        }

        return new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
    }

    private static QuestCatalog? Load(IConfiguration settings, string root, ItemTable items, out string? found, out string? problem) =>
        QuestCatalog.LoadConfigured(settings.GetSection(QuestOptions.Section), root, items, settings.GetSection(RoomOptions.Section), out found, out problem);
}
