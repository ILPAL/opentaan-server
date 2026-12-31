using OpenTaan.Protocol;
using OpenTaan.Protocol.Accounts;
using OpenTaan.Protocol.Quests;

namespace OpenTaan.Tests.Protocol;

/// <summary>Quest bodies written by hand with different values in neighbouring fields.</summary>
public sealed class QuestCodecTests
{
    private const int RewardSize = 12;

    private static readonly QuestReward Choice = new(QuestRewardKind.Item, 0x31323334, 0x3536, new GameDateTime(0x3738393A), Gender.Female);

    private static readonly QuestInfo Quest = new(
        0x06070809, "Đồng đội", 0x0A, true, "Chơi cùng bạn", 0x0B0C, 0x0D0E0F10, 0x11,
        [
            new QuestReward(QuestRewardKind.Gold, 0x12131415, 0x1617, new GameDateTime(0x18191A1B), Gender.Unspecified),
            new QuestReward(QuestRewardKind.Experience, 0x21222324, 0x2526, GameDateTime.Never, Gender.Male),
        ],
        [
            Choice,
            new QuestReward(QuestRewardKind.Event, 0xE1E2E3E4, 0xE5E6, new GameDateTime(0x27E8E9EA), Gender.Unspecified),
            new QuestReward(QuestRewardKind.LevelExperience, 0xF1F2F3F4, 0xF5F6, new GameDateTime(0x28F8F9FA), Gender.Female),
        ],
        [
            new QOjtParamGameMap(0x41, 0x42, 0x4344, 0x4546, 0x4748494A, true, 203),
            new QOjtParamGameWeapon(0x51, 0x52, 0x5354, 0x5556, 0x5758595A, false, 0x5B5C),
            new QOjtParamGameType(0x61, 0x62, 0x6364, 0x6566, 0x6768696A, true, QOjtParamGameType.AnyMode, 0x6B),
            new QOjtParamEmotion(0x71, 0x72, 0x7374, 0x7576, 0x7778797A, 0x7B7C, QuestEmotion.Smile, 0x7D7E),
            new QOjtParamFriend(0x81, 0x82, 0x8384, 0x8586, 0x8788898A, PlayWithCondition.Character, 0x8B8C8D8E),
            new QOjtParamEatItemBox(0x91, 0x92, 0x9394, 0x9596, 0x9798999A, ItemBoxCatch.CardGame),
            new QOjtParamKillEnemy(0xA1, 0xA2, 0xA3A4, 0xA5A6, 0xA7A8A9AA),
            new QOjtParamGuildPoint(0xB1, 0xB2, 0xB3B4, 0xB5B6, 0xB7B8B9BA),
            new QOjtParamAchieveLevel(0xC1, 0xC2, 0xC3C4, 0xC5C6, 0xC7C8C9CA, 0xCBCCCDCE),
        ],
        0xD1);

    [Fact]
    public void AStartCarriesTheWholeQuestAfterItsId()
    {
        var start = new QcStart(0x01, 0x02030405, Quest);
        byte[] expected = [.. Header(QcStart.RegistryId), .. QuestBytes()];

        Assert.Equal(expected, Encoded.Bytes(start.Write));
        var read = QcStart.TryRead(expected).Packet!;
        Assert.Equal((start.CharacterSlot, start.QuestId), (read.CharacterSlot, read.QuestId));
        AssertIsQuest(read.Quest);
    }

    [Fact]
    public void TheListCarriesTheQuestsThenTheIdsOfThoseCompleted()
    {
        var list = new PcUpdateQuestList(0x01, [Quest], [0xD2D3D4D5, 0xD6D7D8D9]);
        byte[] expected =
        [
            .. Encoded.UInt32(PcUpdateQuestList.RegistryId), 0x01,
            .. Encoded.UInt32(1), .. QuestBytes(),
            .. Encoded.UInt32(2), .. Encoded.UInt32(0xD2D3D4D5), .. Encoded.UInt32(0xD6D7D8D9),
        ];

        Assert.Equal(expected, Encoded.Bytes(list.Write));
        var read = PcUpdateQuestList.TryRead(expected).Packet!;
        Assert.Equal(list.CharacterSlot, read.CharacterSlot);
        AssertIsQuest(Assert.Single(read.Quests));
        Assert.Equal(list.CompletedQuestIds, read.CompletedQuestIds);
    }

    [Fact]
    public void AListCanHaveNoQuestsOfEitherKind()
    {
        var list = new PcUpdateQuestList(0x01, [], []);
        byte[] expected = [.. Encoded.UInt32(PcUpdateQuestList.RegistryId), 0x01, .. Encoded.UInt32(0), .. Encoded.UInt32(0)];

        Assert.Equal(expected, Encoded.Bytes(list.Write));
        var read = PcUpdateQuestList.TryRead(expected).Packet!;
        Assert.Empty(read.Quests);
        Assert.Empty(read.CompletedQuestIds);
    }

    [Fact]
    public void AQuestCanHaveEmptyTextAndLists()
    {
        var daily = new QuestInfo(0x06070809, string.Empty, QuestInfo.DailySortGroup, false, string.Empty, 0x0A0B, 0x0C0D0E0F, 0x10, [], [], [], 0x11);
        var list = new PcUpdateQuestList(0x01, [daily], []);
        byte[] expected =
        [
            .. Encoded.UInt32(PcUpdateQuestList.RegistryId), 0x01, .. Encoded.UInt32(1),
            .. Encoded.UInt32(QuestInfo.RegistryId), .. Encoded.UInt32(0x06070809), .. Encoded.Utf16(string.Empty), 1, 0,
            .. Encoded.Utf16(string.Empty), .. Encoded.UInt16(0x0A0B), .. Encoded.UInt32(0x0C0D0E0F), 0x10,
            .. Encoded.UInt32(0), .. Encoded.UInt32(0), .. Encoded.UInt32(0), 0x11,
            .. Encoded.UInt32(0),
        ];

        Assert.Equal(expected, Encoded.Bytes(list.Write));
        var read = Assert.Single(PcUpdateQuestList.TryRead(expected).Packet!.Quests);
        Assert.Equal(daily.SortGroup, read.SortGroup);
        Assert.Empty(read.Rewards);
        Assert.Empty(read.Choices);
        Assert.Empty(read.Objectives);
    }

    [Fact]
    public void AnUpdateCarriesTheObjectiveIndexItsCountAndTwoMoreValues()
    {
        var update = new QcObjectiveUpdate(0x01, 0x02030405, 0x06070809, 0x0A0B, 0x0C0D0E0F, 0x10111213);
        byte[] expected =
        [
            .. Header(QcObjectiveUpdate.RegistryId), .. Encoded.UInt32(0x06070809), .. Encoded.UInt16(0x0A0B),
            .. Encoded.UInt32(0x0C0D0E0F), .. Encoded.UInt32(0x10111213),
        ];

        Assert.Equal(expected, Encoded.Bytes(update.Write));
        Assert.Equal(update, QcObjectiveUpdate.TryRead(expected).Packet);
    }

    [Fact]
    public void CompletionNamesOnlyTheSlotAndQuest()
    {
        var complete = new QcComplete(0x01, 0x02030405);
        var expected = Header(QcComplete.RegistryId);

        Assert.Equal(expected, Encoded.Bytes(complete.Write));
        Assert.Equal(complete, QcComplete.TryRead(expected).Packet);
    }

    [Theory]
    [InlineData(0u, 0u)]
    [InlineData(0x06070809u, 0x06070809u)]
    [InlineData(null, uint.MaxValue)]
    public void AClaimCarriesTheChoiceIndexOrEveryBitSetForNone(uint? choiceIndex, uint value)
    {
        var claim = new QqReward(0x01, 0x02030405, choiceIndex);
        byte[] expected = [.. Header(QqReward.RegistryId), .. Encoded.UInt32(value)];

        Assert.Equal(expected, Encoded.Bytes(claim.Write));
        Assert.Equal(claim, QqReward.TryRead(expected).Packet);
    }

    [Fact]
    public void AClaimIsAnsweredWithTheStatusAndChosenRewardInline()
    {
        var answer = new QrReward(0x01, 0x02030405, QuestRewardStatus.Given, Choice);
        byte[] expected = [.. Header(QrReward.RegistryId), 0, .. ChoiceBytes()];

        Assert.Equal(expected, Encoded.Bytes(answer.Write));
        Assert.Equal(answer, QrReward.TryRead(expected).Packet);
    }

    [Theory]
    [InlineData(QuestRewardStatus.Given, 0)]
    [InlineData(QuestRewardStatus.Failed, 1)]
    [InlineData(QuestRewardStatus.InventoryFull, 2)]
    public void AnAnswerWithNoChoiceStillCarriesAnEntryOfZeros(QuestRewardStatus status, byte number)
    {
        var answer = new QrReward(0x01, 0x02030405, status, null);
        byte[] expected = [.. Header(QrReward.RegistryId), number, .. new byte[RewardSize]];

        Assert.Equal(expected, Encoded.Bytes(answer.Write));
        Assert.Equal(answer, QrReward.TryRead(expected).Packet);
    }

    [Fact]
    public void AnAbandonRequestNamesOnlyTheSlotAndQuest()
    {
        var request = new QqAbandon(0x01, 0x02030405);
        var expected = Header(QqAbandon.RegistryId);

        Assert.Equal(expected, Encoded.Bytes(request.Write));
        Assert.Equal(request, QqAbandon.TryRead(expected).Packet);
    }

    [Theory]
    [InlineData(QuestAbandonStatus.Dropped, 0)]
    [InlineData(QuestAbandonStatus.Refused, 1)]
    public void AnAbandonAnswerAddsTheStatus(QuestAbandonStatus status, byte number)
    {
        var answer = new QrAbandon(0x01, 0x02030405, status);
        byte[] expected = [.. Header(QrAbandon.RegistryId), number];

        Assert.Equal(expected, Encoded.Bytes(answer.Write));
        Assert.Equal(answer, QrAbandon.TryRead(expected).Packet);
    }

    [Theory]
    [InlineData(QuestEmotion.Tell, 19u)]
    [InlineData(QuestEmotion.Smile, 20u)]
    [InlineData(QuestEmotion.Cry, 21u)]
    [InlineData(QuestEmotion.Love, 22u)]
    [InlineData(QuestEmotion.Ooh, 23u)]
    [InlineData(QuestEmotion.Think, 24u)]
    [InlineData((QuestEmotion)0x0708090A, 0x0708090Au)]
    public void AnEmotionReportCarriesTheRoomSlotThenTheFullEmotionId(QuestEmotion emotion, uint number)
    {
        var report = new PcQuestEmotion(0x01, 0x02030405, 0x06, emotion);
        byte[] expected = [.. Header(PcQuestEmotion.RegistryId), 0x06, .. Encoded.UInt32(number)];

        Assert.Equal(expected, Encoded.Bytes(report.Write));
        Assert.Equal(report, PcQuestEmotion.TryRead(expected).Packet);
    }

    [Theory]
    [InlineData(PlayWithCondition.Friend, 1u)]
    [InlineData(PlayWithCondition.GuildMate, 2u)]
    [InlineData(PlayWithCondition.Character, 3u)]
    public void APlayWithReportRepeatsTheConditionAndCharacterId(PlayWithCondition condition, uint number)
    {
        var report = new PcQuestFriend(0x01, 0x02030405, condition, 0x06070809);
        byte[] expected = [.. Header(PcQuestFriend.RegistryId), .. Encoded.UInt32(number), .. Encoded.UInt32(0x06070809)];

        Assert.Equal(expected, Encoded.Bytes(report.Write));
        Assert.Equal(report, PcQuestFriend.TryRead(expected).Packet);
    }

    [Fact]
    public void AStartWithAnotherObjectInPlaceOfTheQuestIsRefused()
    {
        byte[] body = [.. Header(QcStart.RegistryId), .. Encoded.UInt32(QOjtParamKillEnemy.RegistryId), .. QuestBytes()[sizeof(uint)..]];

        Assert.Equal(PacketError.WrongRegistryId, QcStart.TryRead(body).Error);
    }

    [Fact]
    public void AQuestWithAnInvalidEventFlagIsRefused()
    {
        byte[] body =
        [
            .. Header(QcStart.RegistryId), .. QuestHead(eventFlag: 2),
            .. Encoded.UInt32(0), .. Encoded.UInt32(0), .. Encoded.UInt32(0), 0xD1,
        ];

        Assert.Equal(PacketError.UnexpectedValue, QcStart.TryRead(body).Error);
    }

    [Fact]
    public void AnObjectiveWhoseKindDisagreesWithItsClassIsRefused()
    {
        var body = StartWithObjective(QOjtParamKillEnemy.RegistryId, 16);

        Assert.Equal(PacketError.UnexpectedValue, QcStart.TryRead(body).Error);
    }

    [Theory]
    [InlineData("QOjtParamLetter")]
    [InlineData("QOjtParamBuyItem")]
    public void AnObjectiveOfAKindNotReadYetIsUnsupported(string wireName)
    {
        var body = StartWithObjective(RegistryIds.Of(wireName), 15);

        Assert.Equal(PacketError.Unsupported, QcStart.TryRead(body).Error);
    }

    [Fact]
    public void AnObjectOfAnotherClassIsNotAnObjective()
    {
        var body = StartWithObjective(QuestInfo.RegistryId, 15);

        Assert.Equal(PacketError.WrongRegistryId, QcStart.TryRead(body).Error);
    }

    [Fact]
    public void AChoiceOfKindZeroMustBeAllZeros()
    {
        for (var index = 1; index < RewardSize; index++)
        {
            var choice = new byte[RewardSize];
            choice[index] = 1;
            byte[] body = [.. Header(QrReward.RegistryId), 0, .. choice];

            Assert.Equal(PacketError.UnexpectedValue, QrReward.TryRead(body).Error);
        }
    }

    [Fact]
    public void NeitherRewardListAllowsAnEntryOfKindZero()
    {
        byte[] start = [.. Header(QcStart.RegistryId), .. QuestHead()];
        byte[] entry = [.. Encoded.UInt32(1), .. new byte[RewardSize]];
        byte[] reward = [.. start, .. entry, .. Encoded.UInt32(0), .. Encoded.UInt32(0), 0];
        byte[] choice = [.. start, .. Encoded.UInt32(0), .. entry, .. Encoded.UInt32(0), 0];

        Assert.Equal(PacketError.UnexpectedValue, QcStart.TryRead(reward).Error);
        Assert.Equal(PacketError.UnexpectedValue, QcStart.TryRead(choice).Error);
    }

    [Fact]
    public void AnUnknownRewardKindOrGenderIsRefused()
    {
        byte[] answer = [.. Header(QrReward.RegistryId), 0];
        var choice = ChoiceBytes();

        Assert.Equal(PacketError.UnexpectedValue, QrReward.TryRead([.. answer, 6, .. choice[1..]]).Error);
        Assert.Equal(PacketError.UnexpectedValue, QrReward.TryRead([.. answer, .. choice[..^1], 3]).Error);
    }

    [Fact]
    public void ARewardCannotExpirePastTheEndOfItsDay()
    {
        byte[] body =
        [
            .. Header(QrReward.RegistryId), 0, 3, .. Encoded.UInt32(0x31323334), .. Encoded.UInt16(0x3536),
            .. Encoded.UInt32(0xFFFF393A), 2,
        ];

        Assert.Equal(PacketError.UnexpectedValue, QrReward.TryRead(body).Error);
    }

    [Fact]
    public void AnUnknownStatusIsRefused()
    {
        Assert.Equal(PacketError.UnexpectedValue, QrReward.TryRead([.. Header(QrReward.RegistryId), 3, .. ChoiceBytes()]).Error);
        Assert.Equal(PacketError.UnexpectedValue, QrAbandon.TryRead([.. Header(QrAbandon.RegistryId), 2]).Error);
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(4u)]
    [InlineData(0x01000001u)]
    public void AnUnknownConditionIsRefusedInBothTheQuestAndTheReport(uint condition)
    {
        byte[] fields = [.. Encoded.UInt32(condition), .. Encoded.UInt32(0x06070809)];

        Assert.Equal(PacketError.UnexpectedValue, QcStart.TryRead(StartWithObjective(QOjtParamFriend.RegistryId, 13, fields)).Error);
        Assert.Equal(PacketError.UnexpectedValue, PcQuestFriend.TryRead([.. Header(PcQuestFriend.RegistryId), .. fields]).Error);
    }

    [Fact]
    public void AnUnknownCatchOrWinFlagIsRefused()
    {
        Assert.Equal(PacketError.UnexpectedValue, QcStart.TryRead(StartWithObjective(QOjtParamEatItemBox.RegistryId, 14, 3)).Error);
        Assert.Equal(PacketError.UnexpectedValue, QcStart.TryRead(StartWithObjective(QOjtParamGameMap.RegistryId, 1, 2, 203, 0)).Error);
    }

    [Theory]
    [InlineData(ItemBoxCatch.Ghost, 0)]
    [InlineData(ItemBoxCatch.Shot, 1)]
    [InlineData(ItemBoxCatch.CardGame, 2)]
    public void ABoxObjectiveSaysHowToCatchIt(ItemBoxCatch caught, byte number)
    {
        var body = StartWithObjective(QOjtParamEatItemBox.RegistryId, 14, number);
        var read = QcStart.TryRead(body).Packet!;

        Assert.Equal(caught, Assert.IsType<QOjtParamEatItemBox>(Assert.Single(read.Quest.Objectives)).Catch);
        Assert.Equal(body, Encoded.Bytes(read.Write));
    }

    [Fact]
    public void TheObjectiveKeepsTheWholeEmotionId()
    {
        byte[] fields = [.. Encoded.UInt16(0x1112), .. Encoded.UInt32(0x13141516), .. Encoded.UInt16(0x1718)];
        var body = StartWithObjective(QOjtParamEmotion.RegistryId, 12, fields);

        var read = QcStart.TryRead(body).Packet!;
        var objective = Assert.IsType<QOjtParamEmotion>(Assert.Single(read.Quest.Objectives));
        Assert.Equal((QuestEmotion)0x13141516, objective.EmotionId);
        Assert.Equal(body, Encoded.Bytes(read.Write));
    }

    [Fact]
    public void AModeObjectiveKeepsBothBytesOfTheMode()
    {
        var body = StartWithObjective(QOjtParamGameType.RegistryId, 3, 0, 0x12, 0x11, 0);

        var read = QcStart.TryRead(body).Packet!;
        var objective = Assert.IsType<QOjtParamGameType>(Assert.Single(read.Quest.Objectives));
        Assert.Equal(0x1112, objective.Mode);
        Assert.Equal(body, Encoded.Bytes(read.Write));
    }

    [Fact]
    public void ACountLargerThanTheBodyIsRefusedBeforeTheListIsRead()
    {
        byte[] list = [.. Encoded.UInt32(PcUpdateQuestList.RegistryId), 0x01];
        byte[] start = [.. Header(QcStart.RegistryId), .. QuestHead()];
        var empty = Encoded.UInt32(0);
        var one = Encoded.UInt32(1);

        // One byte short of even the smallest entry of each list.
        Assert.Equal(PacketError.CountOutOfRange, PcUpdateQuestList.TryRead([.. list, .. one, .. new byte[37]]).Error);
        Assert.Equal(PacketError.CountOutOfRange, PcUpdateQuestList.TryRead([.. list, .. empty, .. one, .. new byte[3]]).Error);
        Assert.Equal(PacketError.CountOutOfRange, QcStart.TryRead([.. start, .. one, .. new byte[RewardSize - 1]]).Error);
        Assert.Equal(PacketError.CountOutOfRange, QcStart.TryRead([.. start, .. empty, .. one, .. new byte[RewardSize - 1]]).Error);
        Assert.Equal(PacketError.CountOutOfRange, QcStart.TryRead([.. start, .. empty, .. empty, .. one, .. new byte[14]]).Error);
    }

    [Fact]
    public void ABodyCutShortOrWithBytesLeftOverIsRefused()
    {
        (byte[] Body, Func<byte[], PacketError> Read)[] packets =
        [
            (Encoded.Bytes(new PcUpdateQuestList(1, [Quest], [2]).Write), body => PcUpdateQuestList.TryRead(body).Error),
            (Encoded.Bytes(new QcStart(1, 2, Quest).Write), body => QcStart.TryRead(body).Error),
            (Encoded.Bytes(new QcObjectiveUpdate(1, 2, 3, 4, 5, 6).Write), body => QcObjectiveUpdate.TryRead(body).Error),
            (Encoded.Bytes(new QcComplete(1, 2).Write), body => QcComplete.TryRead(body).Error),
            (Encoded.Bytes(new QqReward(1, 2, null).Write), body => QqReward.TryRead(body).Error),
            (Encoded.Bytes(new QrReward(1, 2, QuestRewardStatus.Given, Choice).Write), body => QrReward.TryRead(body).Error),
            (Encoded.Bytes(new QrReward(1, 2, QuestRewardStatus.Failed, null).Write), body => QrReward.TryRead(body).Error),
            (Encoded.Bytes(new QqAbandon(1, 2).Write), body => QqAbandon.TryRead(body).Error),
            (Encoded.Bytes(new QrAbandon(1, 2, QuestAbandonStatus.Dropped).Write), body => QrAbandon.TryRead(body).Error),
            (Encoded.Bytes(new PcQuestEmotion(1, 2, 3, QuestEmotion.Cry).Write), body => PcQuestEmotion.TryRead(body).Error),
            (Encoded.Bytes(new PcQuestFriend(1, 2, PlayWithCondition.Friend, 3).Write), body => PcQuestFriend.TryRead(body).Error),
        ];

        foreach (var (body, read) in packets)
        {
            Assert.Equal(PacketError.None, read(body));
            Assert.All(Enumerable.Range(0, body.Length), length => Assert.NotEqual(PacketError.None, read(body[..length])));
            Assert.Equal(PacketError.TrailingBytes, read([.. body, 0x00]));
        }
    }

    private static void AssertIsQuest(QuestInfo read)
    {
        Assert.Equal((Quest.QuestId, Quest.Title, Quest.SortGroup, Quest.IsEvent), (read.QuestId, read.Title, read.SortGroup, read.IsEvent));
        Assert.Equal((Quest.Description, Quest.Order, Quest.Field1C, Quest.Field20), (read.Description, read.Order, read.Field1C, read.Field20));
        Assert.Equal(Quest.Rewards, read.Rewards);
        Assert.Equal(Quest.Choices, read.Choices);
        Assert.Equal(Quest.Objectives, read.Objectives);
        Assert.Equal(Quest.CurrentStep, read.CurrentStep);
    }

    private static byte[] Header(uint registryId) => [.. Encoded.UInt32(registryId), 0x01, .. Encoded.UInt32(0x02030405)];

    private static byte[] ChoiceBytes() => [3, .. Encoded.UInt32(0x31323334), .. Encoded.UInt16(0x3536), .. Encoded.UInt32(0x3738393A), 2];

    private static byte[] QuestHead(byte eventFlag = 1) =>
    [
        .. Encoded.UInt32(QuestInfo.RegistryId), .. Encoded.UInt32(0x06070809), .. Encoded.Utf16("Đồng đội"), 0x0A, eventFlag,
        .. Encoded.Utf16("Chơi cùng bạn"), .. Encoded.UInt16(0x0B0C), .. Encoded.UInt32(0x0D0E0F10), 0x11,
    ];

    private static byte[] ObjectiveHead(uint id, byte field08, byte kind, byte step, ushort count, ushort target, uint field10) =>
        [.. Encoded.UInt32(id), field08, kind, step, .. Encoded.UInt16(count), .. Encoded.UInt16(target), .. Encoded.UInt32(field10)];

    private static byte[] StartWithObjective(uint id, byte kind, params byte[] rest) =>
    [
        .. Header(QcStart.RegistryId), .. QuestHead(), .. Encoded.UInt32(0), .. Encoded.UInt32(0), .. Encoded.UInt32(1),
        .. ObjectiveHead(id, 0x41, kind, 0x42, 0x4344, 0x4546, 0x4748494A), .. rest, 0xD1,
    ];

    private static byte[] QuestBytes() =>
    [
        .. QuestHead(),
        .. Encoded.UInt32(2),
        2, .. Encoded.UInt32(0x12131415), .. Encoded.UInt16(0x1617), .. Encoded.UInt32(0x18191A1B), 0,
        1, .. Encoded.UInt32(0x21222324), .. Encoded.UInt16(0x2526), .. Encoded.UInt32(uint.MaxValue), 1,
        .. Encoded.UInt32(3), .. ChoiceBytes(),
        4, .. Encoded.UInt32(0xE1E2E3E4), .. Encoded.UInt16(0xE5E6), .. Encoded.UInt32(0x27E8E9EA), 0,
        5, .. Encoded.UInt32(0xF1F2F3F4), .. Encoded.UInt16(0xF5F6), .. Encoded.UInt32(0x28F8F9FA), 2,
        .. Encoded.UInt32(9),
        .. ObjectiveHead(QOjtParamGameMap.RegistryId, 0x41, 1, 0x42, 0x4344, 0x4546, 0x4748494A), 1, .. Encoded.UInt16(203),
        .. ObjectiveHead(QOjtParamGameWeapon.RegistryId, 0x51, 2, 0x52, 0x5354, 0x5556, 0x5758595A), 0, .. Encoded.UInt16(0x5B5C),
        .. ObjectiveHead(QOjtParamGameType.RegistryId, 0x61, 3, 0x62, 0x6364, 0x6566, 0x6768696A), 1, .. Encoded.UInt16(100), 0x6B,
        .. ObjectiveHead(QOjtParamEmotion.RegistryId, 0x71, 12, 0x72, 0x7374, 0x7576, 0x7778797A), .. Encoded.UInt16(0x7B7C), .. Encoded.UInt32(20), .. Encoded.UInt16(0x7D7E),
        .. ObjectiveHead(QOjtParamFriend.RegistryId, 0x81, 13, 0x82, 0x8384, 0x8586, 0x8788898A), .. Encoded.UInt32(3), .. Encoded.UInt32(0x8B8C8D8E),
        .. ObjectiveHead(QOjtParamEatItemBox.RegistryId, 0x91, 14, 0x92, 0x9394, 0x9596, 0x9798999A), 2,
        .. ObjectiveHead(QOjtParamKillEnemy.RegistryId, 0xA1, 15, 0xA2, 0xA3A4, 0xA5A6, 0xA7A8A9AA),
        .. ObjectiveHead(QOjtParamGuildPoint.RegistryId, 0xB1, 16, 0xB2, 0xB3B4, 0xB5B6, 0xB7B8B9BA),
        .. ObjectiveHead(QOjtParamAchieveLevel.RegistryId, 0xC1, 17, 0xC2, 0xC3C4, 0xC5C6, 0xC7C8C9CA), .. Encoded.UInt32(0xCBCCCDCE),
        0xD1,
    ];
}
