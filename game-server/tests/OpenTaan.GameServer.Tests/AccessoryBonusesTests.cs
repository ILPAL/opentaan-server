using OpenTaan.GameServer.Matches;
using OpenTaan.Protocol.Items;

namespace OpenTaan.Tests.GameServer;

/// <summary>What the abilities a character wears add to a match's pay. Every value is invented.</summary>
public sealed class AccessoryBonusesTests
{
    private static readonly MatchDeeds Lost = default;
    private static readonly MatchDeeds Won = new(Won: true, Medals: 0, Kills: 0, WonAsCaptain: false, Survived: false);

    public static TheoryData<byte, byte, MatchDeeds, ulong> EachKind => new()
    {
        { AbilityTypes.MatchExperience, AbilityTypes.MatchGold, Lost, 1 },
        { AbilityTypes.MatchExperience, AbilityTypes.MatchGold, Won with { Medals = 3, Kills = 4 }, 1 },
        { AbilityTypes.WinExperience, AbilityTypes.WinGold, Lost with { Survived = true }, 0 },
        { AbilityTypes.WinExperience, AbilityTypes.WinGold, Won, 1 },
        { AbilityTypes.LossExperience, AbilityTypes.LossGold, Lost, 1 },
        { AbilityTypes.LossExperience, AbilityTypes.LossGold, Won, 0 },
        { AbilityTypes.MedalExperience, AbilityTypes.MedalGold, Won with { Kills = 5 }, 0 },
        { AbilityTypes.MedalExperience, AbilityTypes.MedalGold, Lost with { Medals = 3 }, 3 },
        { AbilityTypes.KillExperience, AbilityTypes.KillGold, Won with { Medals = 3 }, 0 },
        { AbilityTypes.KillExperience, AbilityTypes.KillGold, Lost with { Kills = 7 }, 7 },
        { AbilityTypes.CaptainWinExperience, AbilityTypes.CaptainWinGold, Won, 0 },
        { AbilityTypes.CaptainWinExperience, AbilityTypes.CaptainWinGold, Won with { WonAsCaptain = true }, 1 },
        { AbilityTypes.SurvivalExperience, AbilityTypes.SurvivalGold, Won, 0 },
        { AbilityTypes.SurvivalExperience, AbilityTypes.SurvivalGold, Lost with { Survived = true }, 1 },
        { AbilityTypes.FourthItemSlot, 7, Won with { Medals = 1, Kills = 1, WonAsCaptain = true, Survived = true }, 0 },
    };

    [Theory]
    [MemberData(nameof(EachKind))]
    public void EachAbilityPaysItsShareOnceForEveryTimeItsMatchDoesWhatItAsks(byte experienceType, byte goldType, MatchDeeds deeds, ulong times)
    {
        Assert.Equal((50 * times, 0ul), AccessoryBonuses.Of(new Earning(1_000, 2_000), Wearing(new ItemOption(experienceType, 5)), deeds));
        Assert.Equal((0ul, 60 * times), AccessoryBonuses.Of(new Earning(1_000, 2_000), Wearing(new ItemOption(goldType, 3)), deeds));
    }

    [Fact]
    public void SharesAreAddedBeforeAFractionIsDroppedAndAPercentageIsTheDecimalItsTextShows()
    {
        // 5 per cent of 10 twice is 1, where either alone is nothing.
        var twice = Wearing(new ItemOption(AbilityTypes.MatchExperience, 5), new ItemOption(AbilityTypes.WinExperience, 5));
        Assert.Equal((1ul, 0ul), AccessoryBonuses.Of(new Earning(10, 10), twice, Won));
        Assert.Equal((0ul, 0ul), AccessoryBonuses.Of(new Earning(10, 10), twice, Lost));

        Assert.Equal((144ul, 0ul), AccessoryBonuses.Of(new Earning(1_000, 1_000), Wearing(new ItemOption(AbilityTypes.MatchExperience, 14.4f)), Lost));
    }

    [Fact]
    public void AValueNoAccessoryHasNeitherTakesPayAwayNorOverflows()
    {
        var paid = new Earning(uint.MaxValue, uint.MaxValue);

        Assert.Equal((0ul, 0ul), AccessoryBonuses.Of(paid, Wearing(new ItemOption(AbilityTypes.MatchExperience, -50)), Lost));
        Assert.Equal((uint.MaxValue * 100ul * 255, 0ul),
            AccessoryBonuses.Of(paid, Wearing(new ItemOption(AbilityTypes.KillExperience, float.MaxValue)), Lost with { Kills = 255 }));
    }

    private static OptionList Wearing(params ItemOption[] options) => new(options);
}
