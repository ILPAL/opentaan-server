using OpenTaan.GameServer.Accounts;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Friends;
using OpenTaan.GameServer.Inventories;
using OpenTaan.GameServer.Matches;
using OpenTaan.Protocol.Characters;
using OpenTaan.Protocol.Friends;
using OpenTaan.Protocol.GamePlay;
using OpenTaan.Protocol.Items;
using OpenTaan.Protocol.Matches;
using OpenTaan.Protocol.Results;
using OpenTaan.Protocol.Rooms;
using static OpenTaan.Tests.GameServer.Matching;
using static OpenTaan.Tests.GameServer.Playing;

namespace OpenTaan.Tests.GameServer;

/// <summary>How shots and gifts reach the result rows and payouts through real connections.</summary>
public sealed class MatchStatisticsFlowTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyAcceptedEnemyHitsCountAndAConfirmedKillCreditsItsShooterAndPriorTeammateOnce(bool fell)
    {
        var services = Services(time: new ManualTime());
        await using var first = await ArriveAsync(services, ChannelId, "Kimi", "Linh");
        await using var second = await ArriveAsync(services, ChannelId, "Rồng", "Hoang");
        await TeamRoomAsync(first, second);
        await StartedAsync(first, first, second);
        await first.SendAsync(Loading(0, 1));
        await second.SendAsync(Loading(2, 3));
        await TeamTurnToldAsync(0, first, second);

        var opening = ShotWith(0, Damage(2, 250), Damage(2, 275), Damage(0, 800), Damage(1, 800), Damage(100, 800), Death(3));
        await second.SendAsync(opening);
        await QuietAsync(second, first);
        await FireAsync(first, opening, second);
        await first.SendAsync(opening);
        await QuietAsync(first, second);
        await FinishedAsync(0, first, second);
        await TeamTurnPassedAsync(0, 2, first, second);
        await FireAsync(second, ShotWith(2, Damage(1, 400)), first);
        await FinishedAsync(2, first, second);
        await TeamTurnPassedAsync(2, 1, first, second);

        var finisher = ShotWith(1, Damage(2, 900), Death(2));
        await FireAsync(first, finisher, second);
        await first.SendAsync(new PqGamePlayMakeGhost(2));
        await QuietAsync(first, second);
        await second.SendAsync(new PqGamePlayMakeGhost(2));
        await EveryoneToldAsync(new PcGamePlayMakeGhost(2, MatchRules.StartX, MatchRules.StartY, 1), PcGamePlayMakeGhost.TryRead, first, second);
        await second.SendAsync(new PqGamePlayMakeGhost(2));
        await QuietAsync(second, first);
        await FinishedAsync(1, first, second);
        await TeamTurnPassedAsync(1, 3, first, second);
        await TeamPassedAsync(second, 3, 0, first, second);

        // A dead target, wrong action, and a damage value with the sign bit set count as a miss.
        // A fall or a ghost report matching only an earlier shot earns no kill.
        GameScenarioCommand[] miss = [Damage(2, 800), Damage(3, 800, type: 0), Damage(3, uint.MaxValue)];
        if (fell)
        {
            await FireAsync(first, ShotWith(0, [.. miss, Death(3)]), second);
            var fall = new PcGamePlayDeathByDrop(3, 0x0506, 0x0708);
            await second.SendAsync(fall);
            await EveryoneToldAsync(fall, PcGamePlayDeathByDrop.TryRead, first);
        }
        else
        {
            await FireAsync(first, ShotWith(0, miss), second);
            await second.SendAsync(new PqGamePlayMakeGhost(3));
        }

        await EveryoneToldAsync(new PcGamePlayMakeGhost(3, 0x0102, 0x0304, 1), PcGamePlayMakeGhost.TryRead, first, second);
        await FinishedAsync(0, first, second);

        var (_, result) = await ResultToldAsync(first, second);
        Assert.Equal(1, result.WinningTeam);
        Assert.Equal(((byte)0, 525u, 0.5f, 1u), StatsOf(result.Slots[0]));
        Assert.Equal(((byte)1, 900u, 1f, 0u), StatsOf(result.Slots[1]));
        Assert.Equal(((byte)0, 400u, 1f, 0u), StatsOf(result.Slots[2]));
        Assert.Equal(((byte)0, 0u, 0f, 0u), StatsOf(result.Slots[3]));
        Assert.Equal((67u, 199u), (result.Slots[0].ExpReward, result.Slots[0].GoldEarned));
        Assert.Equal((211u, 403u), (result.Slots[1].ExpReward, result.Slots[1].GoldEarned));
        Assert.Equal(new ResultBonus(4, 100, 100), Assert.Single(result.Slots[1].Bonuses));
        Assert.All(result.Slots.Where(row => row.SlotIndex != 1), row => Assert.Empty(row.Bonuses));
        Assert.Equal((44u, 130u), (result.Slots[2].ExpReward, result.Slots[2].GoldEarned));
        await PayToldAsync(first, 0, 67, 199);
        await PayToldAsync(first, 1, 211, 403);
        await PayToldAsync(second, 0, 44, 130);
        await PayToldAsync(second, 1, 40, 120);
        await QuietAsync(first, second);
    }

    [Fact]
    public async Task AssistsForEachEnemyBreakTheMvpTieAfterEqualDamageAndKills()
    {
        var rewards = SessionHarness.ShippedRewardOptions();
        rewards.AssistSupportPoints = 250;
        var services = Services(time: new ManualTime(), rewards: rewards);
        await using var first = await ArriveAsync(services, ChannelId, "Kimi", "Linh");
        await using var second = await ArriveAsync(services, ChannelId, "Rồng", "Hoang");
        await TeamRoomAsync(first, second);
        await StartedAsync(first, first, second);
        await first.SendAsync(Loading(0, 1));
        await second.SendAsync(Loading(2, 3));
        await TeamTurnToldAsync(0, first, second);

        await FireAsync(first, ShotWith(0, Damage(2, 50), Damage(3, 50)), second);
        await FinishedAsync(0, first, second);
        await TeamTurnPassedAsync(0, 2, first, second);
        await FireAsync(second, ShotWith(2, Damage(0, 100)), first);
        await FinishedAsync(2, first, second);
        await TeamTurnPassedAsync(2, 1, first, second);

        await FireAsync(first, ShotWith(1, Damage(2, 1), Death(2), Damage(3, 1), Death(3)), second);
        await GhostToldAsync(second, 2, direction: 1, first, second);
        await GhostToldAsync(second, 3, direction: 0, first, second);
        await FinishedAsync(1, first, second);

        var (_, result) = await ResultToldAsync(first, second);
        Assert.Equal(((byte)0, 100u, 1f, 2u), StatsOf(result.Slots[0]));
        Assert.Equal(1, result.Slots[0].SupportMedalAward);
        Assert.Equal(((byte)0, 100u, 1f, 0u), StatsOf(result.Slots[2]));
        Assert.Equal(new ResultBonus(4, 100, 100), Assert.Single(result.Slots[0].Bonuses));
        Assert.All(result.Slots.Skip(1), row => Assert.Empty(row.Bonuses));
        await PayToldAsync(first, 0, 161, 283);
        await PayToldAsync(first, 1, 135, 360);
        await PayToldAsync(second, 0, 41, 122);
        await PayToldAsync(second, 1, 40, 120);
        await QuietAsync(first, second);
    }

    [Theory]
    [InlineData(false, 317u, 662u, 224u, 100u, 100u, (byte)1)]
    [InlineData(true, 324u, 617u, 228u, 75u, 46u, (byte)0)]
    public async Task TeamMatchSettingsDetermineMedalsCardOffersAndKeptPay(
        bool customRewards, uint experience, uint gold, uint cardGold, uint bonusExperience, uint bonusGold, byte medalAward)
    {
        var rewards = SessionHarness.ShippedRewardOptions();
        if (customRewards)
        {
            rewards.TeamMatchExperiencePerKill = 30;
            rewards.TeamMatchGoldPerKill = 54;
            rewards.TeamMatchExperiencePerThousandDamage = 12;
            rewards.TeamMatchGoldPerThousandDamage = 33;
            rewards.ForceMedalDamageThreshold = 3001;
            rewards.KillMedalKillsThreshold = 4;
            rewards.MvpBonusExperience = 75;
            rewards.MvpBonusGold = 46;
        }

        rewards.CardGoldWeight = 1;
        rewards.CardExperienceWeight = 0;
        rewards.CardMinimumPercent = 40;
        rewards.CardMaximumPercent = 40;
        var store = new ScriptedCharacterStore();
        var services = Services(time: new ManualTime(), rewards: rewards, characters: store);
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var enemies = await ArriveAsync(services, ChannelId, "Rồng", "Hoang");
        await using var allies = await ArriveAsync(services, ChannelId, "Linh", "Nhung");
        await using var enemy = await ArriveAsync(services, ChannelId, "Dung");
        Player[] everyone = [host, enemies, allies, enemy];
        await TeamRoomAsync(host, enemies, allies, enemy);
        await StartedAsync(host, everyone);
        await host.SendAsync(Loading(0));
        await enemies.SendAsync(Loading(2, 3));
        await allies.SendAsync(Loading(1, 4));
        await enemy.SendAsync(Loading(6));
        await TeamTurnToldAsync(0, everyone);

        await FireAsync(host, ShotWith(0, Damage(2, 1000), Death(2), Damage(3, 1000), Death(3), Damage(6, 1000), Death(6)), enemies, allies, enemy);
        await GhostToldAsync(enemies, 2, direction: 0, everyone);
        await GhostToldAsync(enemies, 3, direction: 0, everyone);
        await GhostToldAsync(enemy, 6, direction: 0, everyone);
        await FinishedAsync(0, everyone);

        var (offers, result) = await ResultToldAsync(everyone);
        var hero = result.Slots[0];
        Assert.Equal(((byte)3, 3000u, 1f, 0u), StatsOf(hero));
        Assert.Equal((medalAward, medalAward, (byte)0), (hero.ForceMedalAward, hero.KillMedalAward, hero.SupportMedalAward));
        Assert.Equal(new ResultBonus(ResultBonus.MedalType, bonusExperience, bonusGold), Assert.Single(hero.Bonuses));
        Assert.Equal((experience, gold, gold), (hero.ExpReward, hero.GoldEarned, hero.GoldReward));
        Assert.Equal(new ExpResult(2, experience, 300, 791), hero.Levels[^1]);
        Assert.Equal(new GameRewardGold("Gold", host.CharacterIds[0], cardGold, false, 0), offers.Rewards[0]);
        Assert.Equal(new PcUpdateExp(0, 2, experience, 300, 791), await host.ReceiveAsync<PcUpdateExp>(PcUpdateExp.TryRead));
        Assert.Equal(PcUpdateMoney.GoldOf(0, gold), await host.ReceiveAsync<PcUpdateMoney>(PcUpdateMoney.TryRead));
        await PayToldAsync(enemies, 0, 40, 120);
        await PayToldAsync(enemies, 1, 40, 120);
        await PayToldAsync(allies, 0, 60, 180);
        await PayToldAsync(allies, 1, 60, 180);
        await PayToldAsync(enemy, 0, 40, 120);

        await host.SendAsync(new PqResultSelectCard(7, 0));
        await EveryoneToldAsync(new PrResultSelectCard(7, 0), PrResultSelectCard.TryRead, everyone);
        Assert.Equal(PcUpdateMoney.GoldOf(0, gold + cardGold), await host.ReceiveAsync<PcUpdateMoney>(PcUpdateMoney.TryRead));
        var saved = (await store.CharacterAsync("Kimi")).Info;
        Assert.Equal((experience, gold + cardGold), (saved.CurrentExperience, saved.Gold));
        Assert.Equal(((uint)medalAward, (uint)medalAward, 0u), (saved.ForceMedals, saved.KillMedals, saved.SupportMedals));
        await QuietAsync(everyone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConfirmedTeammatesBothEarnFriendshipOnTopOfOtherMatchPay(bool blockSecondFriend)
    {
        var characters = new InMemoryCharacterStore();
        var friends = new InMemoryFriendStore(characters);
        var services = SessionHarness.Services(requireRegistration: false, characterStore: characters,
            friendStore: friends, channelOptions: Channels(), time: new ManualTime());
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var enemies = await ArriveAsync(services, ChannelId, "Rồng", "Hoang");
        await using var allies = await ArriveAsync(services, ChannelId, "Linh", "Nhung");
        await using var enemy = await ArriveAsync(services, ChannelId, "Dung");
        Player[] everyone = [host, enemies, allies, enemy];
        var cancel = TestContext.Current.CancellationToken;
        var owner = Assert.Single(host.Characters);
        foreach (var peer in new[] { allies.Characters[0], allies.Characters[1], enemies.Characters[0] })
        {
            Assert.Equal(FriendOutcome.Requested, (await friends.RequestAsync(owner.CharacterId, peer.Name, cancel)).Outcome);
            var admitted = await friends.AdmitAsync(peer.CharacterId, owner.CharacterId, owner.Name, true, cancel);
            Assert.Equal(FriendOutcome.Confirmed, admitted.Outcome);
        }

        var pending = await friends.RequestAsync(allies.CharacterIds[0], allies.Characters[1].Name, cancel);
        Assert.Equal(FriendOutcome.Requested, pending.Outcome);
        await TeamRoomAsync(host, enemies, allies, enemy);
        await StartedAsync(host, everyone);
        if (blockSecondFriend)
        {
            var blockedId = allies.CharacterIds[1];
            var row = Assert.Single(await friends.ListAsync(owner.CharacterId, cancel), friend => friend.CharacterId == blockedId);
            var replies = new List<OpenTaan.Protocol.IPacket>();
            await services.FriendActions.BlockAsync(host.Connection.Session, owner.CharacterId,
                new PqBlockFriend(blockedId, row.RecordId, true), replies.Add, cancel);
            Assert.Equal(new PrBlockFriend(0, blockedId, true), Assert.Single(replies));
        }

        await host.SendAsync(Loading(0));
        await enemies.SendAsync(Loading(2, 3));
        await allies.SendAsync(Loading(1, 4));
        await enemy.SendAsync(Loading(6));
        await TeamTurnToldAsync(0, everyone);
        await FireAsync(host, ShotWith(0, Damage(2, 1000), Death(2), Damage(3, 1000), Death(3), Damage(6, 1000), Death(6)),
            enemies, allies, enemy);
        await GhostToldAsync(enemies, 2, direction: 0, everyone);
        await GhostToldAsync(enemies, 3, direction: 0, everyone);
        await GhostToldAsync(enemy, 6, direction: 0, everyone);
        await FinishedAsync(0, everyone);

        var (_, result) = await ResultToldAsync(everyone);
        var friendship = new ResultBonus(ResultBonus.FriendshipType, 10, 30);
        var hostBonus = blockSecondFriend ? friendship : friendship with { Experience = 20, Gold = 60 };
        Assert.Equal([hostBonus, new ResultBonus(ResultBonus.MedalType, 100, 100)], result.Slots[0].Bonuses);
        Assert.Equal(friendship, Assert.Single(result.Slots[1].Bonuses));
        Assert.Equal(blockSecondFriend ? [] : [friendship], result.Slots[4].Bonuses);
        Assert.All(new[] { 2, 3, 6 }, slot => Assert.Empty(result.Slots[slot].Bonuses));

        var experience = 317 + hostBonus.Experience;
        var gold = 662 + hostBonus.Gold;
        Assert.Equal((experience, gold), (result.Slots[0].ExpReward, result.Slots[0].GoldReward));
        Assert.Equal(new PcUpdateExp(0, 2, experience, 300, 791), await host.ReceiveAsync(PcUpdateExp.TryRead));
        Assert.Equal(PcUpdateMoney.GoldOf(0, gold), await host.ReceiveAsync(PcUpdateMoney.TryRead));
        await PayToldAsync(allies, 0, 70, 210);
        await PayToldAsync(allies, 1, blockSecondFriend ? 60u : 70u, blockSecondFriend ? 180u : 210u);
        await PayToldAsync(enemies, 0, 40, 120);
        await PayToldAsync(enemies, 1, 40, 120);
        await PayToldAsync(enemy, 0, 40, 120);
        var paid = (await characters.FindByIdAsync(owner.CharacterId, cancel))!.Info;
        Assert.Equal((experience, gold), (paid.CurrentExperience, paid.Gold));
    }

    [Fact]
    public async Task AccessoriesPayAShareOfTheMatchsOwnPayForWhatTheirWearerDidUnlessTheyHadExpired()
    {
        var rewards = SessionHarness.ShippedRewardOptions();
        rewards.KillMedalKillsThreshold = 2;
        var time = new ManualTime();
        var characters = new InMemoryCharacterStore(new InMemoryAccountStore(0));
        var services = Services(time: time, random: new ScriptedChance(0), rewards: rewards, characters: characters);
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var enemy = await ArriveAsync(services, ChannelId, "Rồng");
        await using var ally = await ArriveAsync(services, ChannelId, "Linh");
        await using var otherEnemy = await ArriveAsync(services, ChannelId, "Dung");
        Player[] everyone = [host, enemy, ally, otherEnemy];
        foreach (var player in everyone)
        {
            await WearBraceletAsync(characters, player, time.GetUtcNow().AddDays(player == otherEnemy ? -7 : 0));
        }

        await TeamRoomAsync(GameMode.CaptainItems, host, enemy, ally, otherEnemy);
        var start = await StartedAsync(host, everyone);
        Assert.Equal([0, 2], start.CaptainSlots.Skip(1));
        await host.SendAsync(Loading(0));
        await enemy.SendAsync(Loading(2));
        await ally.SendAsync(Loading(1));
        await otherEnemy.SendAsync(Loading(3));
        await TeamTurnToldAsync(0, everyone);
        await FireAsync(host, ShotWith(0, Damage(2, 1000), Death(2), Damage(3, 1000), Death(3)), enemy, ally, otherEnemy);
        await GhostToldAsync(enemy, 2, direction: 0, everyone);
        await GhostToldAsync(otherEnemy, 3, direction: 0, everyone);
        await FinishedAsync(0, everyone);

        // The captain that won, alive, with a medal and two kills: 10 + 20 + 80 + 2 x 160 + 1000 + 2000
        // per cent of 165 experience, and half of that of 435 gold. The MVP's bonus is not shared in,
        // and the card is drawn from the match's own pay.
        var (offers, result) = await ResultToldAsync(everyone);
        Assert.Equal([new ResultBonus(ResultBonus.AccessoryType, 5_659, 7_460), new ResultBonus(ResultBonus.MedalType, 100, 100)], result.Slots[0].Bonuses);
        Assert.Equal((165u + 5_659 + 100, 435u + 7_460 + 100), (result.Slots[0].ExpReward, result.Slots[0].GoldReward));
        Assert.Equal(435u * 40 / 100, Assert.IsType<GameRewardGold>(offers.Rewards[0]).Amount);

        // One that won, alive: 10 + 20 + 2000 per cent. A captain that lost, as a ghost: 10 + 40.
        Assert.Equal([new ResultBonus(ResultBonus.AccessoryType, 1_218, 1_827)], result.Slots[1].Bonuses);
        Assert.Equal([new ResultBonus(ResultBonus.AccessoryType, 20, 30)], result.Slots[2].Bonuses);
        Assert.Empty(result.Slots[3].Bonuses);
        await PayToldAsync(enemy, 0, 60, 150);
        await PayToldAsync(otherEnemy, 0, 40, 120);
        await host.ReceiveAsync<PcUpdateExp>(PcUpdateExp.TryRead);
        Assert.Equal(PcUpdateMoney.GoldOf(0, 7_995), await host.ReceiveAsync<PcUpdateMoney>(PcUpdateMoney.TryRead));
        var paid = (await characters.FindByIdAsync(host.CharacterIds[0], TestContext.Current.CancellationToken))!.Info;
        Assert.Equal((5_924u, 7_995u), (paid.CurrentExperience, paid.Gold));
    }

    [Fact]
    public async Task AccessoriesPayForAMissionClearedAliveButNotForItsKills()
    {
        var rooms = SessionHarness.ShippedRoomOptions();
        rooms.Missions = new Dictionary<ushort, byte> { [0] = 1 };
        var time = new ManualTime();
        var characters = new InMemoryCharacterStore(new InMemoryAccountStore(0));
        var services = Services(rooms: rooms, time: time, characters: characters);
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await WearBraceletAsync(characters, host, time.GetUtcNow());
        await MissionRoomAsync(host);
        await StartedAsync(host, host);
        await LevelBegunAsync(1, host);
        await FirstTurnAsync(1, 0, host);
        await FireAsync(host, ShotWith(0, Damage(100, 5_000), Death(100)));
        await host.SendAsync(Asking(PqGameSessionStartMissionLevel.NoNextLevel));
        await FinishedAsync(0, host);

        // 10 + 20 + 2000 per cent of 40 experience, and half of that of 60 gold.
        var (_, result) = await ResultToldAsync(host);
        Assert.Equal((byte)1, result.Slots[0].KillStat);
        Assert.Equal([new ResultBonus(ResultBonus.AccessoryType, 812, 609)], result.Slots[0].Bonuses);
        Assert.Equal((852u, 669u), (result.Slots[0].ExpReward, result.Slots[0].GoldReward));
    }

    [Theory]
    [InlineData(false, 150u, (byte)1)]
    [InlineData(false, 200u, (byte)0)]
    [InlineData(true, 200u, (byte)1)]
    [InlineData(true, 250u, (byte)0)]
    public async Task AGiftFromAFourthItemSlotCountsOnlyForAWearerOfTheAbilityThatGivesOne(bool wearsNecklace, uint supportThreshold, byte medalAward)
    {
        var rewards = SessionHarness.ShippedRewardOptions();
        rewards.ItemGiftSupportPoints = 50;
        rewards.SupportMedalPointsThreshold = supportThreshold;
        var characters = new InMemoryCharacterStore(new InMemoryAccountStore(0));
        var services = Services(time: new ManualTime(), random: new ScriptedChance(0), rewards: rewards, characters: characters);
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var enemy = await ArriveAsync(services, ChannelId, "Rồng");
        await using var ally = await ArriveAsync(services, ChannelId, "Linh");
        if (wearsNecklace)
        {
            await characters.GrantAsync(ally.CharacterIds[0],
                [new ItemGrant(SessionHarness.NecklaceId, 1, Days: null, WornAs: 12, 0, 0, 0) { Options = new OptionList([new ItemOption(AbilityTypes.Necklace, 1)]) }],
                DateTimeOffset.UnixEpoch, TestContext.Current.CancellationToken);
        }

        Player[] everyone = [host, enemy, ally];
        await TeamRoomAsync(GameMode.CaptainItems, host, enemy, ally);
        await StartedAsync(host, everyone);
        await host.SendAsync(Loading(0));
        await enemy.SendAsync(Loading(2));
        await ally.SendAsync(Loading(1));
        await TeamTurnToldAsync(0, everyone);

        for (byte item = 0; item < 5; item++)
        {
            await ItemRelayedAsync(ally, new PcGamePlayUseItem(1, 1, GhostGift: 0, CaptainGift: 1, item, ItemId: 0x0A01), everyone);
        }

        await enemy.SendAsync(new PcGamePlayGiveUp());
        var (_, result) = await ResultToldAsync(everyone);
        Assert.Equal(medalAward, result.Slots[1].SupportMedalAward);
    }

    [Theory]
    [InlineData(false, 50u, 500u, (byte)0)]
    [InlineData(true, 50u, 500u, (byte)1)]
    [InlineData(false, 54u, 480u, (byte)1)]
    public async Task CaptainAndGhostGiftsCountOncePerItemSlotTowardTheSupportMedal(
        bool sendFinalGift, uint pointsPerGift, uint supportThreshold, byte medalAward)
    {
        var rewards = SessionHarness.ShippedRewardOptions();
        rewards.ItemGiftSupportPoints = pointsPerGift;
        rewards.SupportMedalPointsThreshold = supportThreshold;
        var services = Services(time: new ManualTime(), random: new ScriptedChance(0), rewards: rewards);
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var enemy = await ArriveAsync(services, ChannelId, "Rồng");
        await using var ally = await ArriveAsync(services, ChannelId, "Linh");
        Player[] everyone = [host, enemy, ally];
        await TeamRoomAsync(GameMode.CaptainItems, host, enemy, ally);
        var start = await StartedAsync(host, everyone);
        Assert.Equal(0, start.CaptainSlots[1]);
        await host.SendAsync(Loading(0));
        await enemy.SendAsync(Loading(2));
        await ally.SendAsync(Loading(1));
        await TeamTurnToldAsync(0, everyone);

        var captainGift = new PcGamePlayUseItem(1, 1, GhostGift: 0, CaptainGift: 1, ItemSlot: 0, ItemId: 0x0A01);
        var ghostGift = captainGift with { GhostGift = 1, CaptainGift = 0 };
        await ItemRelayedAsync(ally, ghostGift, everyone); // The giver is still alive.
        await ItemRelayedAsync(ally, new PcGamePlayUseItem(1, 2, GhostGift: 0, CaptainGift: 1, ItemSlot: 0, ItemId: 0x0A01), everyone);
        await ItemRelayedAsync(ally, captainGift with { ItemSlot = 0xFF }, everyone);
        await ItemRelayedAsync(ally, captainGift with { GhostGift = 1 }, everyone);
        await ItemRelayedAsync(ally, captainGift with { ItemId = 0 }, everyone);
        await ItemRelayedAsync(ally, captainGift with { ItemId = ushort.MaxValue }, everyone);
        for (byte item = 0; item < 3; item++)
        {
            await ItemRelayedAsync(ally, captainGift with { ItemSlot = item }, everyone);
        }

        await ItemRelayedAsync(ally, captainGift with { ItemId = 0x0A02 }, everyone);
        await TeamPassedAsync(host, 0, 2, everyone);
        await FireAsync(enemy, ShotWith(2, Damage(1, 1000), Death(1)), host, ally);
        await GhostToldAsync(ally, 1, direction: 0, everyone);
        await FinishedAsync(2, everyone);
        await TeamTurnPassedAsync(2, 0, everyone);

        // Three items on each of the next two turns bring the gift count to nine.
        for (var turn = 0; turn < 2; turn++)
        {
            await ItemRelayedAsync(ally, captainGift, everyone); // The giver is now a ghost.
            for (byte item = 0; item < 3; item++)
            {
                await ItemRelayedAsync(ally, ghostGift with { ItemSlot = item }, everyone);
            }

            await ItemRelayedAsync(ally, ghostGift, everyone);
            await TeamPassedAsync(host, 0, 2, everyone);
            await ItemRelayedAsync(ally, ghostGift, everyone); // The current turn is the other team's.
            await TeamPassedAsync(enemy, 2, 0, everyone);
        }

        if (sendFinalGift)
        {
            await ItemRelayedAsync(ally, ghostGift, everyone);
        }

        await FireAsync(host, ShotWith(0), enemy, ally);
        await ItemRelayedAsync(ally, ghostGift with { ItemSlot = 1 }, everyone); // The captain has already fired.
        await FinishedAsync(0, everyone);
        await TeamTurnPassedAsync(0, 2, everyone);
        await enemy.SendAsync(new PcGamePlayGiveUp());

        var (_, result) = await ResultToldAsync(everyone);
        var helper = result.Slots[1];
        Assert.Equal(((byte)0, 0u, 0f, 0u), StatsOf(helper));
        Assert.Equal(((byte)0, (byte)0, medalAward),
            (helper.ForceMedalAward, helper.KillMedalAward, helper.SupportMedalAward));
        Assert.Equal((60u, 180u), (helper.ExpReward, helper.GoldEarned));
        Assert.All(result.Slots, row => Assert.Empty(row.Bonuses));
        await PayToldAsync(host, 0, 60, 180);
        await PayToldAsync(ally, 0, 60, 180);
        await QuietAsync(everyone);
    }

    [Fact]
    public async Task MissionEnemySlotsCanBeKilledAgainOnTheNextLevelAndStatsDoNotRaiseMissionPayOrAwardMedals()
    {
        var rooms = SessionHarness.ShippedRoomOptions();
        rooms.Missions = new Dictionary<ushort, byte> { [0] = 2 };
        var services = Services(rooms: rooms, time: new ManualTime());
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await MissionRoomAsync(host);
        await StartedAsync(host, host);
        await LevelBegunAsync(1, host);
        await FirstTurnAsync(1, 0, host);

        await FireAsync(host, ShotWith(0, Damage(100, 600), Death(100), Death(100), Damage(100, 600), Damage(101, 900), Death(101, type: 7)));
        await host.SendAsync(Asking(2));
        await FinishedAsync(0, host);
        await EveryoneToldAsync(new PcGameSessionStartMissionLevel(2), PcGameSessionStartMissionLevel.TryRead, host);
        await FirstTurnAsync(2, 0, host);
        await FireAsync(host, ShotWith(0, Damage(100, 1500), Death(100), Damage(0, 500)));
        await host.SendAsync(Asking(PqGameSessionStartMissionLevel.NoNextLevel));
        await FinishedAsync(0, host);

        var (_, result) = await ResultToldAsync(host);
        var row = result.Slots[0];
        Assert.Equal(((byte)3, 3000u, 1f, 0u), StatsOf(row));
        Assert.Equal(((byte)0, (byte)0, (byte)0), (row.ForceMedalAward, row.KillMedalAward, row.SupportMedalAward));
        Assert.Equal((40u, 60u), (row.ExpReward, row.GoldEarned));
        Assert.Empty(row.Bonuses);
        await PayToldAsync(host, 0, 40, 60);
        await QuietAsync(host);
    }

    [Fact]
    public async Task ACharacterWhoGivesUpStillShowsItsStatsWithoutPayOrMedals()
    {
        var services = Services(time: new ManualTime());
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await AtFirstTeamTurnAsync(host, guest);
        await FireAsync(host, ShotWith(0, Damage(2, 3250)), guest);
        await FinishedAsync(0, host, guest);
        await TeamTurnPassedAsync(0, 2, host, guest);
        await host.SendAsync(new PcGamePlayGiveUp());

        var (_, result) = await ResultToldAsync(host, guest);
        var row = result.Slots[0];
        Assert.Equal(((byte)0, 3250u, 1f, 0u), StatsOf(row));
        Assert.Equal(((byte)0, (byte)0, (byte)0), (row.ForceMedalAward, row.KillMedalAward, row.SupportMedalAward));
        Assert.Equal((false, 0u, 0u), (row.HasReward, row.ExpReward, row.GoldEarned));
        Assert.All(result.Slots, item => Assert.Empty(item.Bonuses));
        await PayToldAsync(guest, 0, 60, 180);
        await QuietAsync(host, guest);
    }

    private static GameScenarioCommandDamage Damage(byte target, uint damage, byte type = 4) =>
        new(target, type, TimingTick: 100, Duration: 0, damage, TargetHpBeforeHit: 1000, DelayValue: 0, StaggerValue: 0);

    private static GameScenarioCommand Death(byte target, byte type = 5) => new(target, type, TimingTick: 100, Duration: 0);

    private static PcGamePlayScenario ShotWith(byte slot, params GameScenarioCommand[] steps) =>
        new(1, slot, new GameScenario(slot, 2, [.. steps, new GameScenarioCommand(slot, 8, 2000, 0)], [], [], 0, 0, [], 0), 0, 0, Report);

    // Puts a bracelet that lasts a day from when it is given on a player's character, with
    // every ability that pays: each its own share of the experience, and half of it of the gold.
    private static async Task WearBraceletAsync(InMemoryCharacterStore characters, Player player, DateTimeOffset given)
    {
        (byte Type, float Percent)[] experience =
        [
            (AbilityTypes.MatchExperience, 10), (AbilityTypes.WinExperience, 20), (AbilityTypes.LossExperience, 40), (AbilityTypes.MedalExperience, 80),
            (AbilityTypes.KillExperience, 160), (AbilityTypes.CaptainWinExperience, 1000), (AbilityTypes.SurvivalExperience, 2000),
        ];
        var options = experience.SelectMany(kind => new[] { new ItemOption(kind.Type, kind.Percent), new ItemOption((byte)(kind.Type + 1), kind.Percent / 2) });
        await characters.GrantAsync(player.CharacterIds[0],
            [new ItemGrant(524_001, 1, Days: 1, WornAs: 13, 0, 0, 0) { Options = new OptionList([.. options]) }],
            given, TestContext.Current.CancellationToken);
    }

    private static async Task FireAsync(Player shooter, PcGamePlayScenario shot, params Player[] others)
    {
        await shooter.SendAsync(shot);
        await EveryoneToldAsync(shot, PcGamePlayScenario.TryRead, others);
    }

    private static async Task GhostToldAsync(Player victim, byte slot, byte direction, params Player[] everyone)
    {
        await victim.SendAsync(new PqGamePlayMakeGhost(slot));
        await EveryoneToldAsync(new PcGamePlayMakeGhost(slot, MatchRules.StartX, MatchRules.StartY, direction), PcGamePlayMakeGhost.TryRead, everyone);
    }

    private static async Task ItemRelayedAsync(Player giver, PcGamePlayUseItem item, Player[] everyone)
    {
        await giver.SendAsync(item);
        await EveryoneToldAsync(item, PcGamePlayUseItem.TryRead, everyone);
    }

    private static async Task<(PcResultSetReward Offers, GameResult Result)> ResultToldAsync(params Player[] players)
    {
        var first = players[0];
        var offers = await first.ReceiveAsync<PcResultSetReward>(PcResultSetReward.TryRead);
        var end = await first.ReceiveAsync<PcGameSessionEndGame>(PcGameSessionEndGame.TryRead);
        foreach (var player in players.Skip(1))
        {
            Assert.Equal(offers, await player.ReceiveAsync<PcResultSetReward>(PcResultSetReward.TryRead));
            Assert.Equal(end, await player.ReceiveAsync<PcGameSessionEndGame>(PcGameSessionEndGame.TryRead));
        }

        return (offers, end.Result);
    }

    private static (byte Kills, uint Damage, float HitRate, uint Assists) StatsOf(GameResultSlot row) =>
        (row.KillStat, row.ForceStat, row.HitRate, row.SupportStat);

    private static async Task PayToldAsync(Player player, byte accountSlot, uint experience, uint gold)
    {
        Assert.Equal(new PcUpdateExp(accountSlot, 1, experience, 0, 300), await player.ReceiveAsync<PcUpdateExp>(PcUpdateExp.TryRead));
        Assert.Equal(PcUpdateMoney.GoldOf(accountSlot, gold), await player.ReceiveAsync<PcUpdateMoney>(PcUpdateMoney.TryRead));
    }
}
