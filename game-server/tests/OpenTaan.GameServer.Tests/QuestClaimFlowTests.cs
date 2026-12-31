using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OpenTaan.GameServer;
using OpenTaan.GameServer.Accounts;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Inventories;
using OpenTaan.GameServer.Matches;
using OpenTaan.GameServer.Quests;
using OpenTaan.GameServer.Rooms;
using OpenTaan.GameServer.Sessions;
using OpenTaan.GameServer.SoulMates;
using OpenTaan.Protocol.Accounts;
using OpenTaan.Protocol.Characters;
using OpenTaan.Protocol.GamePlay;
using OpenTaan.Protocol.Items;
using OpenTaan.Protocol.Lobby;
using OpenTaan.Protocol.Matches;
using OpenTaan.Protocol.Quests;
using OpenTaan.Protocol.Results;
using OpenTaan.Protocol.SoulMates;
using static OpenTaan.Tests.GameServer.Matching;
using static OpenTaan.Tests.GameServer.Playing;

namespace OpenTaan.Tests.GameServer;

/// <summary>Claiming the rewards of quests, through real sessions on loopback sockets. Every quest is invented.</summary>
public sealed class QuestClaimFlowTests
{
    private const uint Welcome = 61;
    private const uint Next = 62;
    private const uint Grow = 63;
    private const uint Grown = 64;
    private const uint Ring = SessionHarness.RingId;

    // Done as it is given.
    private static readonly QuestDefinition WelcomeQuest =
        new(Welcome, "Chào", "Chào bạn.") { Goals = [new ReachLevelGoal(1)], Rewards = [new ExperienceReward(100), new GoldReward(10)] };

    private static readonly QuestDefinition NextQuest =
        new(Next, "Tiếp", "Hạ một đối thủ.") { After = Welcome, Goals = [new KillGoal(1)], Rewards = [new GoldReward(60)] };

    private static readonly QuestDefinition GrowQuest =
        new(Grow, "Lớn", "Đạt level 2.") { Goals = [new ReachLevelGoal(2)], Rewards = [new GoldReward(70)] };

    private static readonly QuestDefinition GrownQuest =
        new(Grown, "Đã lớn", "Đạt level 3.") { MinimumLevel = 2, Goals = [new ReachLevelGoal(3)], Rewards = [new GoldReward(80)] };

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AQuestDoneGivesItsRewardOnceAndIsListedAsCompleted()
    {
        var server = Server(WelcomeQuest);
        await using var player = await ArriveAsync(server.Services, ChannelId, "Kimi", "Rong");
        await EnteredAsync(player, Welcome);
        var before = await InfoAsync(server, player, 1);
        var other = await InfoAsync(server, player, 0);

        Assert.Equal(new QrReward(1, Welcome, QuestRewardStatus.Given, null), await ClaimAsync(player, 1, Welcome));

        Assert.Equal(new PcUpdateExp(1, 1, 100, 0, 300), await player.ReceiveAsync<PcUpdateExp>(PcUpdateExp.TryRead));
        Assert.Equal(PcUpdateMoney.GoldOf(1, before.Gold + 10), await player.ReceiveAsync<PcUpdateMoney>(PcUpdateMoney.TryRead));
        Assert.Equal(new QrReward(1, Welcome, QuestRewardStatus.Failed, null), await ClaimAsync(player, 1, Welcome));
        await QuietAsync(player);
        var after = await InfoAsync(server, player, 1);
        Assert.Equal((100u, before.Gold + 10), (after.CurrentExperience, after.Gold));
        Assert.Equal(other, await InfoAsync(server, player, 0));

        await EnterLobbyAsync(player);
        Assert.Equal([Welcome], (await ListAsync(player)).Quests.Select(quest => quest.QuestId));
        var claimed = await ListAsync(player);
        Assert.Empty(claimed.Quests);
        Assert.Equal([Welcome], claimed.CompletedQuestIds);
        await QuietAsync(player);
    }

    [Fact]
    public async Task AClaimTellsTheLevelReachedThenTheQuestsItOpensThenTheGoalsItReachesAndTheQuestsItFinishes()
    {
        var server = Server(GrownQuest, NextQuest, GrowQuest, WelcomeQuest with { Rewards = [new ExperienceReward(300)] });
        await using var player = await ArriveAsync(server.Services, ChannelId, "Kimi");
        await EnteredAsync(player, Welcome);
        await using var watcher = await ArriveAsync(server.Services, ChannelId, "Rong");
        await EnterLobbyAsync(watcher, player);
        await ListAsync(watcher);
        await watcher.ReceiveAsync<QcComplete>(QcComplete.TryRead);

        Assert.Equal(QuestRewardStatus.Given, (await ClaimAsync(player, 0, Welcome)).Status);

        Assert.Equal(new PcUpdateExp(0, 2, 300, 300, 791), await player.ReceiveAsync<PcUpdateExp>(PcUpdateExp.TryRead));
        var grown = await player.ReceiveAsync<QcStart>(QcStart.TryRead);
        Assert.Equal((Grown, "Đã lớn", 0), (grown.QuestId, grown.Quest.Title, grown.Quest.Order));
        Assert.Equal([new QOjtParamAchieveLevel(0, 0, 0, 1, 0, 3)], grown.Quest.Objectives);
        Assert.Equal(Next, (await player.ReceiveAsync<QcStart>(QcStart.TryRead)).QuestId);
        Assert.Equal(new QcObjectiveUpdate(0, Grow, 0, 1, 0, 0), await player.ReceiveAsync<QcObjectiveUpdate>(QcObjectiveUpdate.TryRead));
        Assert.Equal(new QcComplete(0, Grow), await player.ReceiveAsync<QcComplete>(QcComplete.TryRead));
        foreach (var seer in new[] { player, watcher })
        {
            await seer.ReceiveAsync<PcLobbyUpdateUserList>(PcLobbyUpdateUserList.TryRead);
            Assert.Equal([(player.CharacterIds[0], (ushort)2)], (await seer.ReceiveAsync<PcLobbyUpdateUserList>(PcLobbyUpdateUserList.TryRead))
                .Characters.Select(character => (character.CharacterId, character.Level)));
        }

        await QuietAsync(player, watcher);

        // The quest the level finished pays in turn, and changes no level.
        Assert.Equal(QuestRewardStatus.Given, (await ClaimAsync(player, 0, Grow)).Status);
        await player.ReceiveAsync<PcUpdateMoney>(PcUpdateMoney.TryRead);
        await QuietAsync(player, watcher);
    }

    [Fact]
    public async Task OfRewardsToChooseFromOnlyTheOneChosenIsGivenWithTheRest()
    {
        var server = Server(WelcomeQuest with { Choices = [new GoldReward(1_000), new ExperienceReward(50), new GoldReward(2_000)] });
        await using var player = await ArriveAsync(server.Services, ChannelId, "Kimi");
        await EnteredAsync(player, Welcome);
        var before = await InfoAsync(server, player, 0);

        foreach (var none in new uint?[] { null, 3 })
        {
            Assert.Equal(new QrReward(0, Welcome, QuestRewardStatus.Failed, null), await ClaimAsync(player, 0, Welcome, none));
        }

        var given = await ClaimAsync(player, 0, Welcome, choice: 1);

        Assert.Equal((QuestRewardStatus.Given, QuestRewardKind.Experience, 50u), (given.Status, given.Choice!.Value.Kind, given.Choice.Value.ItemIdOrAmount));
        Assert.Equal(150u, (await player.ReceiveAsync<PcUpdateExp>(PcUpdateExp.TryRead)).CurrentExperience);
        Assert.Equal(PcUpdateMoney.GoldOf(0, before.Gold + 10), await player.ReceiveAsync<PcUpdateMoney>(PcUpdateMoney.TryRead));
        await QuietAsync(player);
    }

    [Theory]
    [InlineData(0, Grow)]
    [InlineData(0, Next)]
    [InlineData(0, 999)]
    [InlineData(1, Welcome)]
    [InlineData(255, Welcome)]
    public async Task AQuestNotDoneOrThatTheSlotDoesNotHoldGivesNothing(byte slot, uint questId)
    {
        var server = Server(WelcomeQuest, NextQuest, GrowQuest);
        await using var player = await ArriveAsync(server.Services, ChannelId, "Kimi");
        await EnteredAsync(player, Welcome);
        var before = await InfoAsync(server, player, 0);

        Assert.Equal(new QrReward(slot, questId, QuestRewardStatus.Failed, null), await ClaimAsync(player, slot, questId));

        await QuietAsync(player);
        Assert.Equal(before, await InfoAsync(server, player, 0));
        await EnterLobbyAsync(player);
        Assert.Equal([Welcome, Grow], (await ListAsync(player)).Quests.Select(quest => quest.QuestId));
    }

    [Theory]
    [InlineData(true, 1, 2)]
    [InlineData(true, 0, 1)]
    [InlineData(true, null, 1)]
    [InlineData(false, 1, 1)]
    public async Task OnlyADailyQuestGivesTwiceAsMuchToANecklaceThatHasNotExpired(bool daily, int? necklaceDaysLeft, int times)
    {
        var time = new ManualTime();
        var server = Server(time, WelcomeQuest with
        {
            Daily = daily,
            Rewards =
            [
                new ExperienceReward(20), new GoldReward(30), new ItemReward(SessionHarness.SoulPointsItemId, 3, Days: 7),
                new ItemReward(Ring), new ItemReward(SessionHarness.BingoMaterialId, 2),
            ],
        });
        await using var player = await ArriveAsync(server.Services, ChannelId, "Rong", "Kimi");
        var kimi = player.CharacterIds[1];
        if (necklaceDaysLeft is { } left)
        {
            await WearNecklaceAsync(server, kimi, time.GetUtcNow().AddDays(left - 1));
        }

        await EnteredAsync(player, Welcome);
        var before = await InfoAsync(server, player, 1);

        Assert.Equal(QuestRewardStatus.Given, (await ClaimAsync(player, 1, Welcome)).Status);

        Assert.Equal((uint)(20 * times), (await player.ReceiveAsync<PcUpdateExp>(PcUpdateExp.TryRead)).CurrentExperience);
        Assert.Equal(PcUpdateMoney.GoldOf(1, before.Gold + (uint)(30 * times)), await player.ReceiveAsync<PcUpdateMoney>(PcUpdateMoney.TryRead));
        foreach (var kind in new[] { InventoryKind.Items, InventoryKind.Bingo })
        {
            var update = await player.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead);
            Assert.Equal((1, InventoryTypeIds.Of(1, kind)), (update.CharacterSlot, update.Inventory.InventoryTypeId));
        }

        await QuietAsync(player);
        Assert.Empty(await server.Characters.ReadItemsAsync(player.CharacterIds[0], Cancel));
        var owned = (await server.Characters.ReadItemsAsync(kimi, Cancel)).Where(item => item.Place.Kind != InventoryKind.Equipment).ToArray();
        var potion = Assert.Single(owned, item => item.Details.ItemId == SessionHarness.SoulPointsItemId);
        Assert.Equal(new ItemDetails(SessionHarness.SoulPointsItemId, (ushort)(3 * times), time.GetUtcNow().AddDays(7), 0, 0, 0), potion.Details);
        var material = Assert.Single(owned, item => item.Details.ItemId == SessionHarness.BingoMaterialId);
        Assert.Equal(new ItemDetails(SessionHarness.BingoMaterialId, (ushort)(2 * times), null, 0, 0, 0), material.Details);
        Assert.Equal(InventoryKind.Bingo, material.Place.Kind);

        // Something to wear comes as so many of its own, each with abilities.
        var rings = owned.Where(item => item.Details.ItemId == Ring).ToArray();
        Assert.Equal(times, rings.Length);
        Assert.All(rings, ring =>
        {
            Assert.Equal(new ItemDetails(Ring, 1, null, 0, 0, 0), ring.Details with { Options = null });
            Assert.NotNull(ring.Details.Options);
        });
    }

    [Fact]
    public async Task ARewardThatLastsPastTheLastDayTheClientCountsIsGivenUntilThatDay()
    {
        var server = Server(WelcomeQuest with { Rewards = [new ItemReward(Ring, Days: ushort.MaxValue)] });
        await using var player = await ArriveAsync(server.Services, ChannelId, "Kimi");
        await EnteredAsync(player, Welcome);

        Assert.Equal(QuestRewardStatus.Given, (await ClaimAsync(player, 0, Welcome)).Status);

        var ring = Assert.Single(await server.Characters.ReadItemsAsync(player.CharacterIds[0], Cancel), item => item.Details.ItemId == Ring);
        Assert.Equal(InventoryRules.LastExpiry.AddSeconds(-1), ring.Details.ExpiresAt);
    }

    [Fact]
    public async Task ARewardThatDoesNotFitIsAnsweredAsSoAndTheQuestStaysWithNothingPaid()
    {
        // One place is free, and two rings need one each.
        var server = Server(WelcomeQuest with { Rewards = [new GoldReward(30), new ItemReward(Ring), new ItemReward(Ring)] });
        await using var player = await ArriveAsync(server.Services, ChannelId, "Kimi");
        await EnteredAsync(player, Welcome);
        await server.Characters.GrantAsync(player.CharacterIds[0],
            [.. Enumerable.Range(0, InventoryCapacity.Of(InventoryKind.Items) - 1).Select(index => new ItemGrant((uint)(530_100 + index), 1, null, null, 0, 0, 0))],
            DateTimeOffset.UtcNow, Cancel);
        var before = await InfoAsync(server, player, 0);

        Assert.Equal(new QrReward(0, Welcome, QuestRewardStatus.InventoryFull, null), await ClaimAsync(player, 0, Welcome));

        await QuietAsync(player);
        Assert.Equal(before, await InfoAsync(server, player, 0));
        Assert.DoesNotContain(await server.Characters.ReadItemsAsync(player.CharacterIds[0], Cancel), item => item.Details.ItemId == Ring);
        await EnterLobbyAsync(player);
        Assert.Equal([Welcome], (await ListAsync(player)).Quests.Select(quest => quest.QuestId));
    }

    [Fact]
    public async Task ExperienceThatRisesWithTheLevelGoesByTheLevelBeforeTheClaim()
    {
        var server = Server(WelcomeQuest with { Rewards = [new ExperienceReward(5_000), new LevelExperienceReward(300)] });
        await using var player = await ArriveAsync(server.Services, ChannelId, "Kimi");
        await server.Characters.KeepMatchAsync(
            new MatchRecord(Guid.NewGuid(), 1, ChannelId, 3, null, 1, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch,
                [new MatchPayment(player.CharacterIds[0], 0, MatchEnding.Played, Won: true, Experience: 791, Gold: 0)]),
            Cancel);
        await EnteredAsync(player, Welcome);
        Assert.Equal(3, (await InfoAsync(server, player, 0)).Level);

        await ClaimAsync(player, 0, Welcome);

        Assert.Equal(791u + 5_000 + 320, (await player.ReceiveAsync<PcUpdateExp>(PcUpdateExp.TryRead)).CurrentExperience);
    }

    [Fact]
    public async Task OfQuestsDoneAsTheyAreGivenOneIsToldOnTheEntryThatGivesThem()
    {
        var server = Server(GrowQuest, WelcomeQuest, WelcomeQuest with { Id = 70 });
        await using var player = await ArriveAsync(server.Services, ChannelId, "Kimi");

        await EnteredAsync(player, Welcome);
        await QuietAsync(player);

        await EnterLobbyAsync(player);
        Assert.Equal(3, (await ListAsync(player)).Quests.Count);
        await QuietAsync(player);
    }

    [Fact]
    public async Task AClaimWaitsItsTurnAmongThePaymentsOfMatchesAndGoesByTheTimeItComes()
    {
        var time = new ManualTime();
        var server = Server(time, WelcomeQuest with { Daily = true });
        await using var player = await ArriveAsync(server.Services, ChannelId, "Kimi");
        await WearNecklaceAsync(server, player.CharacterIds[0], time.GetUtcNow());
        await EnteredAsync(player, Welcome);
        var before = await InfoAsync(server, player, 0);
        var paid = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var payment = server.Payouts.InProgressOrderAsync(() => new ValueTask<bool>(paid.Task), Cancel).AsTask();

        await player.SendAsync(new QqReward(0, Welcome, ChoiceIndex: null));
        var answer = player.ReceiveAsync<QrReward>(QrReward.TryRead);
        await Task.Delay(100, Cancel);

        Assert.False(answer.IsCompleted);
        Assert.Equal(before, await InfoAsync(server, player, 0));

        // Its necklace expires while it waits.
        time.Advance(TimeSpan.FromDays(1));
        paid.SetResult(true);
        Assert.Equal(QuestRewardStatus.Given, (await answer).Status);
        Assert.True(await payment);
        Assert.Equal(100u, (await player.ReceiveAsync<PcUpdateExp>(PcUpdateExp.TryRead)).CurrentExperience);
    }

    [Theory]
    [InlineData(100, 1)]
    [InlineData(280, 2)]
    public async Task AMatchAddsToWhatWasClaimedInItsRoom(uint claimed, ushort levelAfter)
    {
        var server = Server(WelcomeQuest with { Rewards = [new ExperienceReward(claimed)] });
        await using var host = await ArriveAsync(server.Services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(server.Services, ChannelId, "Rong");
        await server.Characters.GiveDueAsync(host.CharacterIds[0], server.Quests, new ClientClock(TimeProvider.System), DateTimeOffset.UtcNow, Cancel);
        await TeamRoomAsync(host, guest);

        await ClaimAsync(host, 0, Welcome);
        await host.ReceiveAsync<PcUpdateExp>(PcUpdateExp.TryRead);
        await QuietAsync(host, guest);
        await StartedAsync(host, host, guest);
        await guest.SendAsync(new PcGamePlayGiveUp());

        await guest.ReceiveAsync<PcResultSetReward>(PcResultSetReward.TryRead);
        var row = (await guest.ReceiveAsync<PcGameSessionEndGame>(PcGameSessionEndGame.TryRead)).Result.Slots[0];
        Assert.Equal(levelAfter, row.CharacterLevel);
        Assert.Equal([claimed, claimed + (uint)row.ExpGained], row.Levels.Select(step => step.TotalExp));
    }

    [Fact]
    public async Task ASoulMateIsToldOfALevelAClaimReachesAndOfNoOtherClaim()
    {
        var characters = new InMemoryCharacterStore();
        var soulMates = new InMemorySoulMateStore(characters);
        var server = Server(characters, soulMates, null, WelcomeQuest, GrowQuest with { Goals = [new ReachLevelGoal(1)], Rewards = [new ExperienceReward(200)] });
        await using var player = await ArriveAsync(server.Services, ChannelId, "Kimi");
        await using var watcher = await ArriveAsync(server.Services, OtherChannelId, "Linh");
        var kimi = player.CharacterIds[0];
        Assert.Equal(SoulMateOutcome.Invited, (await soulMates.InviteAsync(kimi, "Linh", static _ => true, Cancel)).Outcome);
        Assert.Equal(SoulMateOutcome.Accepted, (await soulMates.AnswerAsync(watcher.CharacterIds[0], kimi, true, static _ => true, Cancel)).Outcome);
        await EnterLobbyAsync(watcher);
        var mate = Assert.Single((await watcher.ReceiveAsync<PcSoulMateAddSoulMate>(PcSoulMateAddSoulMate.TryRead)).MateInfos);
        await UntilQuietAsync(watcher);
        await EnterLobbyAsync(player);
        await UntilQuietAsync(player);
        await UntilQuietAsync(watcher);

        await ClaimAsync(player, 0, Welcome);
        await UntilQuietAsync(player);
        await QuietAsync(watcher);
        await ClaimAsync(player, 0, Grow);

        Assert.Equal(new PcSoulMateUpdateMateInfo(mate with { MateLevel = 2 }, string.Empty, 1),
            await watcher.ReceiveAsync<PcSoulMateUpdateMateInfo>(PcSoulMateUpdateMateInfo.TryRead));
        await QuietAsync(watcher);
    }

    // A necklace put on at a time, for a day.
    private static async Task WearNecklaceAsync(QuestServer server, uint characterId, DateTimeOffset from) => await server.Characters.GrantAsync(
        characterId,
        [new(SessionHarness.NecklaceId, 1, Days: 1, WornAs: 12, 0, 0, 0) { Options = new OptionList([new ItemOption(AbilityTypes.Necklace, 1)]) }],
        from, Cancel);

    private static async Task<QrReward> ClaimAsync(Player player, byte slot, uint questId, uint? choice = null)
    {
        await player.SendAsync(new QqReward(slot, questId, choice));
        return await player.ReceiveAsync<QrReward>(QrReward.TryRead);
    }

    private static Task<PcUpdateQuestList> ListAsync(Player player) => player.ReceiveAsync<PcUpdateQuestList>(PcUpdateQuestList.TryRead);

    // The first entry to a lobby, where each character is given its quests and told of the one already done.
    private static async Task EnteredAsync(Player player, uint done)
    {
        await EnterLobbyAsync(player);
        for (byte slot = 0; slot < player.Characters.Count; slot++)
        {
            await ListAsync(player);
            Assert.Equal(new QcComplete(slot, done), await player.ReceiveAsync<QcComplete>(QcComplete.TryRead));
        }
    }

    private static async Task<CharacterInfo> InfoAsync(QuestServer server, Player player, int slot) =>
        (await server.Characters.FindByIdAsync(player.CharacterIds[slot], Cancel))!.Info;

    private static QuestServer Server(params QuestDefinition[] quests) => Server(null, quests);

    private static QuestServer Server(TimeProvider? time, params QuestDefinition[] quests) => Server(new InMemoryCharacterStore(), null, time, quests);

    private static QuestServer Server(
        InMemoryCharacterStore characters, ISoulMateStore? soulMates, TimeProvider? time, params QuestDefinition[] quests)
    {
        var catalog = new QuestCatalog(quests, SessionHarness.TestItems, new RoomOptions());
        var payouts = new MatchPayouts(
            characters, Options.Create(SessionHarness.ShippedRewardOptions()), time ?? TimeProvider.System, NullLogger<MatchPayouts>.Instance);
        return new QuestServer(characters, catalog, payouts, SessionHarness.Services(
            requireRegistration: false,
            characterStore: characters,
            soulMateStore: soulMates,
            channelOptions: Channels(),
            time: time,
            payouts: payouts,
            quests: catalog));
    }

    private sealed record QuestServer(InMemoryCharacterStore Characters, QuestCatalog Quests, MatchPayouts Payouts, SessionServices Services);
}
