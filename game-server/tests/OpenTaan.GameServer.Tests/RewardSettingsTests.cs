using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Matches;
using OpenTaan.GameServer.Rooms;

namespace OpenTaan.Tests.GameServer;

/// <summary>What a match pays: the shipped amounts, how each is worked out, and the settings the server refuses to start with.</summary>
public sealed class RewardSettingsTests
{
    [Fact]
    public void TheShippedRewardsAreTheAmountsAgreedAndTheHarnessStandsInForThem()
    {
        var shipped = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json"), optional: false)
            .Build()
            .GetSection(RewardOptions.Section)
            .Get<RewardOptions>()!;

        Assert.Equal((40u, 120u, 1.5), (shipped.TeamMatchExperience, shipped.TeamMatchGold, shipped.WinMultiplier));
        Assert.Equal((25u, 60u, 10u, 25u),
            (shipped.TeamMatchExperiencePerKill, shipped.TeamMatchGoldPerKill,
                shipped.TeamMatchExperiencePerThousandDamage, shipped.TeamMatchGoldPerThousandDamage));
        Assert.Equal(1000u, shipped.TeamMatchGoldCap);
        Assert.Equal((3000u, 3u, 500u),
            (shipped.ForceMedalDamageThreshold, shipped.KillMedalKillsThreshold, shipped.SupportMedalPointsThreshold));
        Assert.Equal((100u, 50u), (shipped.AssistSupportPoints, shipped.ItemGiftSupportPoints));
        Assert.Equal((100u, 100u), (shipped.MvpBonusExperience, shipped.MvpBonusGold));
        Assert.Equal((10u, 30u), (shipped.FriendshipBonusExperience, shipped.FriendshipBonusGold));
        Assert.Equal((100u, 50u), (shipped.SoulMateWinPoints, shipped.SoulMateLossPoints));
        Assert.Equal((10u, 5u, 2u), (shipped.GuildWinPoints, shipped.GuildLossPoints, shipped.GuildMedalPoints));
        Assert.Equal([(ushort)0, (ushort)1], shipped.MissionExperience.Keys);
        Assert.Equal([40u, 50u, 60u], shipped.MissionExperience[0]);
        Assert.Equal([80u, 100u, 120u], shipped.MissionExperience[1]);
        Assert.Equal((0.25, 1.5), (shipped.MissionLostShare, shipped.MissionGoldPerExperience));
        Assert.Equal((60, 30, 40u, 120u, 50u, 20u),
            (shipped.CardGoldWeight, shipped.CardExperienceWeight, shipped.CardMinimumPercent,
                shipped.CardMaximumPercent, shipped.CardGoldFloor, shipped.CardExperienceFloor));
        Assert.Equal((3, TimeSpan.FromSeconds(2)), (shipped.PayoutAttempts, shipped.PayoutRetryDelay));
        Assert.Null(shipped.Problem(SessionHarness.ShippedRoomOptions().Missions.Keys));

        var harness = SessionHarness.ShippedRewardOptions();
        Assert.Equal(
            (shipped.TeamMatchExperience, shipped.TeamMatchGold, shipped.WinMultiplier, shipped.MissionLostShare, shipped.MissionGoldPerExperience),
            (harness.TeamMatchExperience, harness.TeamMatchGold, harness.WinMultiplier, harness.MissionLostShare, harness.MissionGoldPerExperience));
        Assert.Equal(
            (shipped.TeamMatchExperiencePerKill, shipped.TeamMatchGoldPerKill,
                shipped.TeamMatchExperiencePerThousandDamage, shipped.TeamMatchGoldPerThousandDamage),
            (harness.TeamMatchExperiencePerKill, harness.TeamMatchGoldPerKill,
                harness.TeamMatchExperiencePerThousandDamage, harness.TeamMatchGoldPerThousandDamage));
        Assert.Equal(shipped.TeamMatchGoldCap, harness.TeamMatchGoldCap);
        Assert.Equal(
            (shipped.ForceMedalDamageThreshold, shipped.KillMedalKillsThreshold, shipped.SupportMedalPointsThreshold),
            (harness.ForceMedalDamageThreshold, harness.KillMedalKillsThreshold, harness.SupportMedalPointsThreshold));
        Assert.Equal((shipped.AssistSupportPoints, shipped.ItemGiftSupportPoints), (harness.AssistSupportPoints, harness.ItemGiftSupportPoints));
        Assert.Equal((shipped.MvpBonusExperience, shipped.MvpBonusGold), (harness.MvpBonusExperience, harness.MvpBonusGold));
        Assert.Equal((shipped.FriendshipBonusExperience, shipped.FriendshipBonusGold),
            (harness.FriendshipBonusExperience, harness.FriendshipBonusGold));
        Assert.Equal((shipped.SoulMateWinPoints, shipped.SoulMateLossPoints), (harness.SoulMateWinPoints, harness.SoulMateLossPoints));
        Assert.Equal((shipped.GuildWinPoints, shipped.GuildLossPoints, shipped.GuildMedalPoints),
            (harness.GuildWinPoints, harness.GuildLossPoints, harness.GuildMedalPoints));
        Assert.Equal(shipped.MissionExperience[0], harness.MissionExperience[0]);
        Assert.Equal(shipped.MissionExperience[1], harness.MissionExperience[1]);
        Assert.Equal(
            (shipped.CardGoldWeight, shipped.CardExperienceWeight, shipped.CardMinimumPercent,
                shipped.CardMaximumPercent, shipped.CardGoldFloor, shipped.CardExperienceFloor),
            (harness.CardGoldWeight, harness.CardExperienceWeight, harness.CardMinimumPercent,
                harness.CardMaximumPercent, harness.CardGoldFloor, harness.CardExperienceFloor));
        Assert.Equal((shipped.PayoutAttempts, shipped.PayoutRetryDelay), (harness.PayoutAttempts, harness.PayoutRetryDelay));
    }

    [Fact]
    public void TeamMatchParticipationPaysTheLosers40And120AndTheWinnersHalfAsMuchAgain()
    {
        var rewards = SessionHarness.ShippedRewardOptions();

        Assert.Equal(new Earning(60, 180), rewards.BetweenTeams(won: true));
        Assert.Equal(new Earning(40, 120), rewards.BetweenTeams(won: false));
    }

    [Theory]
    [InlineData(false, (byte)1, 1500u, 80u, 217u)]
    [InlineData(true, (byte)1, 1500u, 120u, 325u)]
    [InlineData(false, (byte)2, 19_000u, 280u, 715u)]
    [InlineData(true, (byte)2, 19_000u, 300u, 1000u)]
    [InlineData(true, byte.MaxValue, uint.MaxValue, 300u, 1000u)]
    public void TeamMatchPayCountsKillsAndPartialThousandsOfDamageBeforeTheWinMultiplierAndCaps(
        bool won, byte kills, uint damage, uint experience, uint gold)
    {
        var stats = new MatchStatistics(kills, damage, 500, 1);

        Assert.Equal(new Earning(experience, gold), SessionHarness.ShippedRewardOptions().BetweenTeams(won, stats));
    }

    [Theory]
    [InlineData((byte)2, 2999u, 499u, (byte)0, (byte)0, (byte)0)]
    [InlineData((byte)2, 3000u, 499u, (byte)1, (byte)0, (byte)0)]
    [InlineData((byte)3, 2999u, 499u, (byte)0, (byte)1, (byte)0)]
    [InlineData((byte)2, 2999u, 500u, (byte)0, (byte)0, (byte)1)]
    [InlineData((byte)6, 6000u, 1000u, (byte)1, (byte)1, (byte)1)]
    public void EachMedalHasItsOwnInclusiveThresholdAndOnlyAwardsOne(
        byte kills, uint damage, uint support, byte forceMedal, byte killMedal, byte supportMedal) =>
        Assert.Equal(new MedalAwards(forceMedal, killMedal, supportMedal),
            MatchRules.MedalsOf(new MatchStatistics(kills, damage, support, 1), default, SessionHarness.ShippedRewardOptions()));

    [Fact]
    public void AFullLifetimeMedalCounterDoesNotReceiveAnAward()
    {
        var progress = new CharacterProgress(1, 0, 0, 0, 0) { ForceMedals = uint.MaxValue };

        Assert.Equal(new MedalAwards(0, 1, 1),
            MatchRules.MedalsOf(new MatchStatistics(3, 3000, 500, 1), progress, SessionHarness.ShippedRewardOptions()));
    }

    [Theory]
    [InlineData((byte)0, true, 40u, 60u)]
    [InlineData((byte)1, true, 50u, 75u)]
    [InlineData((byte)2, true, 60u, 90u)]
    [InlineData((byte)0, false, 10u, 15u)]
    [InlineData((byte)1, false, 12u, 18u)]
    [InlineData((byte)2, false, 15u, 22u)]
    public void AMissionPaysByItsDifficultyAQuarterWhenLostAndOneAndAHalfGoldForEachExperienceFractionsDropped(
        byte difficulty, bool cleared, uint experience, uint gold) =>
        Assert.Equal(new Earning(experience, gold), SessionHarness.ShippedRewardOptions().Mission(0, difficulty, cleared));

    [Fact]
    public void TeamMatchGoldUsesTheConfiguredCeilingAndMissionsUseTheirOwnGoldRate()
    {
        var rewards = SessionHarness.ShippedRewardOptions();
        rewards.TeamMatchExperience = 1000;
        rewards.TeamMatchGold = 3000;
        rewards.TeamMatchGoldCap = 350;
        rewards.MissionExperience = new Dictionary<ushort, IReadOnlyList<uint>> { [0] = [400, 0, 0] };

        Assert.Equal(new Earning(300, 350), rewards.BetweenTeams(won: true));
        Assert.Equal(new Earning(300, 600), rewards.Mission(0, 0, cleared: true));
    }

    [Fact]
    public void AFractionIsDroppedEvenAtAHalfNeverRoundedUpOrToEven()
    {
        var rewards = SessionHarness.ShippedRewardOptions();
        rewards.TeamMatchExperience = 7;
        rewards.TeamMatchGold = 25;
        rewards.MissionExperience = new Dictionary<ushort, IReadOnlyList<uint>> { [0] = [13, 0, 0] };

        Assert.Equal(new Earning(10, 37), rewards.BetweenTeams(won: true));
        Assert.Equal(new Earning(3, 4), rewards.Mission(0, 0, cleared: false));
    }

    [Fact]
    public void AnAmountTooLargeForTheClientIsTheMostItHolds()
    {
        var rewards = SessionHarness.ShippedRewardOptions();
        rewards.TeamMatchGold = uint.MaxValue;
        rewards.TeamMatchGoldCap = uint.MaxValue;

        Assert.Equal(uint.MaxValue, rewards.BetweenTeams(won: true).Gold);
    }

    [Theory]
    [InlineData("a mission the rooms list without its experience", "gives no experience for mission 2")]
    [InlineData("experience for a mission the rooms do not list", "gives experience for mission 5")]
    [InlineData("two amounts for three difficulties", "one amount for each of the 3 difficulties")]
    [InlineData("a negative win multiplier", "WinMultiplier must be a number from 0 up")]
    [InlineData("a lost mission paying more than a clear", "MissionLostShare must be from 0 to 1")]
    [InlineData("negative gold per experience", "MissionGoldPerExperience must be a number from 0 up")]
    [InlineData("no try at a payment", "PayoutAttempts must be at least 1")]
    [InlineData("a negative wait between tries", "PayoutRetryDelay cannot be negative")]
    [InlineData("no card chance", "CardGoldWeight and CardExperienceWeight must be nonnegative")]
    [InlineData("negative card chance", "CardGoldWeight and CardExperienceWeight must be nonnegative")]
    [InlineData("reversed card range", "CardMinimumPercent must be no greater than CardMaximumPercent")]
    [InlineData("zero card floor", "CardGoldFloor and CardExperienceFloor must both be positive")]
    public void RewardsTheServerCannotPayWithAreRefusedNamingWhatIsWrong(string settings, string named)
    {
        var rewards = SessionHarness.ShippedRewardOptions();
        IReadOnlyList<ushort> missions = [0, 1];
        switch (settings)
        {
            case "a mission the rooms list without its experience":
                missions = [0, 1, 2];
                break;
            case "experience for a mission the rooms do not list":
                rewards.MissionExperience = new Dictionary<ushort, IReadOnlyList<uint>> { [0] = [40, 50, 60], [1] = [80, 100, 120], [5] = [1, 2, 3] };
                break;
            case "two amounts for three difficulties":
                rewards.MissionExperience = new Dictionary<ushort, IReadOnlyList<uint>> { [0] = [40, 50], [1] = [80, 100, 120] };
                break;
            case "a negative win multiplier":
                rewards.WinMultiplier = -0.5;
                break;
            case "a lost mission paying more than a clear":
                rewards.MissionLostShare = 1.25;
                break;
            case "negative gold per experience":
                rewards.MissionGoldPerExperience = double.NegativeInfinity;
                break;
            case "no try at a payment":
                rewards.PayoutAttempts = 0;
                break;
            case "a negative wait between tries":
                rewards.PayoutRetryDelay = TimeSpan.FromSeconds(-1);
                break;
            case "no card chance":
                rewards.CardGoldWeight = 0;
                rewards.CardExperienceWeight = 0;
                break;
            case "negative card chance":
                rewards.CardGoldWeight = -1;
                break;
            case "reversed card range":
                rewards.CardMinimumPercent = 121;
                break;
            case "zero card floor":
                rewards.CardGoldFloor = 0;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(settings));
        }

        var rooms = SessionHarness.ShippedRoomOptions();
        rooms.Missions = missions.ToDictionary(mission => mission, _ => (byte)4);
        var result = new RewardOptionsValidation(Options.Create(rooms)).Validate(null, rewards);

        Assert.True(result.Failed);
        Assert.Contains(named, result.FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void TheShippedRewardsAreAcceptedForTheShippedRooms() =>
        Assert.True(new RewardOptionsValidation(Options.Create(SessionHarness.ShippedRoomOptions()))
            .Validate(null, SessionHarness.ShippedRewardOptions()).Succeeded);

    [Theory]
    [InlineData(MatchEnding.Played, true, 0, 0, 0, 10u)]
    [InlineData(MatchEnding.Played, false, 0, 0, 0, 5u)]
    [InlineData(MatchEnding.Played, true, 1, 1, 1, 16u)]
    [InlineData(MatchEnding.Played, false, 0, 1, 0, 7u)]
    [InlineData(MatchEnding.GaveUp, true, 0, 0, 0, 0u)]
    [InlineData(MatchEnding.Left, false, 1, 0, 0, 0u)]
    public void OnlyWhoeverPlayedToTheEndEarnsItsGuildPointsMoreForAWinAndForEachMedal(
        MatchEnding ending, bool won, byte force, byte kill, byte support, uint expected)
    {
        var rewards = SessionHarness.ShippedRewardOptions();
        Assert.Equal(expected, MatchRules.GuildPointsOf(ending, won, new MedalAwards(force, kill, support), rewards));

        rewards.GuildMedalPoints = uint.MaxValue;
        Assert.Equal(force + kill + support > 0 && ending == MatchEnding.Played ? uint.MaxValue : expected,
            MatchRules.GuildPointsOf(ending, won, new MedalAwards(force, kill, support), rewards));
    }
}
