using OpenTaan.GameServer.Accounts;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Inventories;
using OpenTaan.GameServer.Matches;
using OpenTaan.GameServer.Quests;
using OpenTaan.GameServer.Rooms;
using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol.Quests;
using static OpenTaan.Tests.GameServer.Playing;

namespace OpenTaan.Tests.GameServer;

/// <summary>Being given quests, being sent them and dropping them, through real sessions on loopback sockets. Every quest is invented.</summary>
public sealed class QuestFlowTests
{
    private const uint CheckIn = 41;
    private const uint Hunt = 42;
    private const uint First = 51;
    private const uint Second = 52;
    private const uint Grown = 53;

    private static readonly QuestCatalog Catalog = new(
    [
        new QuestDefinition(First, "Trận đầu", "Chơi một trận.") { Goals = [new PlayMatchesGoal(1)], Rewards = [new GoldReward(50)] },
        new QuestDefinition(CheckIn, "Điểm danh", "Chào bạn.") { Daily = true, Rewards = [new GoldReward(10)] },
        new QuestDefinition(Hunt, "Săn", "Hạ 5 đối thủ.") { Daily = true, Goals = [new KillGoal(5)], Rewards = [new ExperienceReward(20)] },
        new QuestDefinition(Second, "Tiếp theo", "Sau trận đầu.") { After = First, Goals = [new KillGoal(1)], Rewards = [new GoldReward(60)] },
        new QuestDefinition(Grown, "Đã lớn", "Từ level 2.") { MinimumLevel = 2, Goals = [new ReachLevelGoal(3)], Rewards = [new GoldReward(70)] },
    ],
    ItemTable.None,
    new RoomOptions());

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task EnteringALobbyGivesEachCharacterItsQuestsAndSendsThemEveryTime()
    {
        var server = Server();
        await using var player = await ArriveAsync(server.Services, ChannelId, "Kimi", "Rong");

        for (var entry = 0; entry < 2; entry++)
        {
            await EnterLobbyAsync(player);
            for (byte slot = 0; slot < 2; slot++)
            {
                var list = await ListAsync(player);
                Assert.Equal(slot, list.CharacterSlot);
                Assert.Equal([First, CheckIn, Hunt], IdsOf(list));
                Assert.Empty(list.CompletedQuestIds);
            }

            await QuietAsync(player);
        }
    }

    [Fact]
    public async Task ACheckInIsSentWithNothingToDo()
    {
        var server = Server();
        await using var player = await ArriveAsync(server.Services, ChannelId, "Kimi");
        await EnterLobbyAsync(player);

        var checkIn = (await ListAsync(player)).Quests.Single(quest => quest.QuestId == CheckIn);

        Assert.Equal(("Điểm danh", QuestInfo.DailySortGroup), (checkIn.Title, checkIn.SortGroup));
        Assert.Empty(checkIn.Objectives);
    }

    [Fact]
    public async Task ALevelReachedOpensItsQuestsAtTheNextLobbyEntry()
    {
        var server = Server();
        await using var player = await ArriveAsync(server.Services, ChannelId, "Kimi", "Rong");
        await EnterLobbyAsync(player);
        await ListAsync(player);
        await ListAsync(player);
        await server.EarnAsync(player.CharacterIds[1], experience: 300);

        await EnterLobbyAsync(player);

        Assert.Equal([First, CheckIn, Hunt], IdsOf(await ListAsync(player)));
        var list = await ListAsync(player);
        Assert.Equal([First, CheckIn, Hunt, Grown], IdsOf(list));
        Assert.Equal([new QOjtParamAchieveLevel(0, 0, 0, 1, 0, 3)], list.Quests[^1].Objectives);
    }

    [Fact]
    public async Task ADailyQuestIsNotDoubledTheNextDayAndCanBeDroppedThen()
    {
        var time = new ManualTime();
        var server = Server(time);
        await using var player = await ArriveAsync(server.Services, ChannelId, "Kimi");
        await EnterLobbyAsync(player);
        await ListAsync(player);

        Assert.Equal(QuestAbandonStatus.Refused, await DropAsync(player, 0, Hunt));

        time.Advance(TimeSpan.FromDays(1));
        await EnterLobbyAsync(player);
        Assert.Equal([First, CheckIn, Hunt], IdsOf(await ListAsync(player)));
        Assert.Equal(QuestAbandonStatus.Dropped, await DropAsync(player, 0, Hunt));

        // Gone for the rest of the day, and back the next.
        await EnterLobbyAsync(player);
        Assert.Equal([First, CheckIn], IdsOf(await ListAsync(player)));
        time.Advance(TimeSpan.FromDays(1));
        await EnterLobbyAsync(player);
        Assert.Equal([First, CheckIn, Hunt], IdsOf(await ListAsync(player)));
    }

    [Fact]
    public async Task ADropTakesTheQuestFromTheCharacterInThatSlotAlone()
    {
        var server = Server();
        await using var player = await ArriveAsync(server.Services, ChannelId, "Kimi", "Rong");
        await EnterLobbyAsync(player);
        await ListAsync(player);
        await ListAsync(player);

        Assert.Equal(QuestAbandonStatus.Dropped, await DropAsync(player, 1, First));

        await EnterLobbyAsync(player);
        Assert.Equal([First, CheckIn, Hunt], IdsOf(await ListAsync(player)));
        Assert.Equal([CheckIn, Hunt], IdsOf(await ListAsync(player)));
    }

    [Theory]
    [InlineData(0, Second)]
    [InlineData(0, 999)]
    [InlineData(1, First)]
    [InlineData(255, First)]
    public async Task ADropOfAQuestTheSlotDoesNotHoldIsAnsweredAsRefused(byte slot, uint questId)
    {
        var server = Server();
        await using var player = await ArriveAsync(server.Services, ChannelId, "Kimi");
        await EnterLobbyAsync(player);
        await ListAsync(player);

        Assert.Equal(QuestAbandonStatus.Refused, await DropAsync(player, slot, questId));

        await EnterLobbyAsync(player);
        Assert.Equal([First, CheckIn, Hunt], IdsOf(await ListAsync(player)));
    }

    [Fact]
    public async Task AClaimIsAnsweredAsFailedAndTheQuestStays()
    {
        var server = Server();
        await using var player = await ArriveAsync(server.Services, ChannelId, "Kimi");
        await EnterLobbyAsync(player);
        await ListAsync(player);

        await player.SendAsync(new QqReward(0, CheckIn, ChoiceIndex: null));

        Assert.Equal(new QrReward(0, CheckIn, QuestRewardStatus.Failed, null), await player.ReceiveAsync<QrReward>(QrReward.TryRead));
        await EnterLobbyAsync(player);
        var list = await ListAsync(player);
        Assert.Contains(CheckIn, IdsOf(list));
        Assert.Empty(list.CompletedQuestIds);
    }

    [Fact]
    public async Task WhatAClientReportsOfAQuestOnItsOwnIsTakenAndNotAnswered()
    {
        var server = Server();
        await using var player = await ArriveAsync(server.Services, ChannelId, "Kimi");

        await player.SendAsync(new PcQuestEmotion(0, Hunt, 3, QuestEmotion.Smile));
        await player.SendAsync(new PcQuestFriend(0, Hunt, PlayWithCondition.Friend, 0));

        await QuietAsync(player);
    }

    [Fact]
    public async Task AServerWithNoQuestsSendsNoList()
    {
        var server = Server(quests: QuestCatalog.None);
        await using var player = await ArriveAsync(server.Services, ChannelId, "Kimi");

        await EnterLobbyAsync(player);

        await QuietAsync(player);
        Assert.Empty((await server.Characters.GiveDueAsync(player.CharacterIds[0], QuestCatalog.None, new(TimeProvider.System), DateTimeOffset.UtcNow, Cancel))!.Quests);
    }

    [Fact]
    public async Task ACharacterWithNothingLeftIsSentAnEmptyList()
    {
        var server = Server(quests: new QuestCatalog([Catalog.Find(First)!], ItemTable.None, new RoomOptions()));
        await using var player = await ArriveAsync(server.Services, ChannelId, "Kimi");
        await EnterLobbyAsync(player);
        await ListAsync(player);
        await DropAsync(player, 0, First);

        await EnterLobbyAsync(player);

        Assert.Empty((await ListAsync(player)).Quests);
    }

    private static Task<PcUpdateQuestList> ListAsync(Player player) => player.ReceiveAsync<PcUpdateQuestList>(PcUpdateQuestList.TryRead);

    private static IEnumerable<uint> IdsOf(PcUpdateQuestList list) => list.Quests.Select(quest => quest.QuestId);

    private static async Task<QuestAbandonStatus> DropAsync(Player player, byte slot, uint questId)
    {
        await player.SendAsync(new QqAbandon(slot, questId));
        var answer = await player.ReceiveAsync<QrAbandon>(QrAbandon.TryRead);
        Assert.Equal((slot, questId), (answer.CharacterSlot, answer.QuestId));
        return answer.Status;
    }

    private static QuestServer Server(TimeProvider? time = null, QuestCatalog? quests = null)
    {
        var accounts = new InMemoryAccountStore(0);
        var characters = new InMemoryCharacterStore(accounts);
        return new QuestServer(characters, SessionHarness.Services(
            requireRegistration: false,
            store: accounts,
            characterStore: characters,
            channelOptions: Channels(),
            time: time,
            quests: quests ?? Catalog));
    }

    private sealed record QuestServer(InMemoryCharacterStore Characters, SessionServices Services)
    {
        // Pays a character for a match of its own.
        public async Task EarnAsync(uint characterId, uint experience) => await Characters.KeepMatchAsync(
            new MatchRecord(Guid.NewGuid(), 1, ChannelId, 3, null, 1, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch,
                [new MatchPayment(characterId, 0, MatchEnding.Played, Won: true, experience, Gold: 0)]),
            Cancel);
    }
}
