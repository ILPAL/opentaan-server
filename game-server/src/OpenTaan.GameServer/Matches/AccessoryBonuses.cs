using OpenTaan.Protocol.Items;

namespace OpenTaan.GameServer.Matches;

/// <summary>What a character did in a match that what it wears can pay a bonus for.</summary>
/// <param name="Won">Whether its team won.</param>
/// <param name="Medals">The medals the match awards it.</param>
/// <param name="Kills">The kills that count: none in a mission, whose enemies are many.</param>
/// <param name="WonAsCaptain">Whether its team won with it as the captain.</param>
/// <param name="Survived">Whether it was alive at the end.</param>
public readonly record struct MatchDeeds(bool Won, int Medals, int Kills, bool WonAsCaptain, bool Survived);

/// <summary>What the abilities a character wears, such as a bracelet's, add to what a match pays it.</summary>
/// <remarks>
/// Each is so many per cent of the match's own pay, counted once for what it asks for, or
/// once for each medal or kill. They are added together before a fraction is dropped.
/// </remarks>
public static class AccessoryBonuses
{
    // Far above any in the client's table: it keeps the sums below well within their types.
    private const float HighestPercent = 10_000;

    private static readonly (byte Experience, byte Gold, Func<MatchDeeds, int> Times)[] Kinds =
    [
        (AbilityTypes.MatchExperience, AbilityTypes.MatchGold, _ => 1),
        (AbilityTypes.WinExperience, AbilityTypes.WinGold, deeds => deeds.Won ? 1 : 0),
        (AbilityTypes.LossExperience, AbilityTypes.LossGold, deeds => deeds.Won ? 0 : 1),
        (AbilityTypes.MedalExperience, AbilityTypes.MedalGold, deeds => deeds.Medals),
        (AbilityTypes.KillExperience, AbilityTypes.KillGold, deeds => deeds.Kills),
        (AbilityTypes.CaptainWinExperience, AbilityTypes.CaptainWinGold, deeds => deeds.WonAsCaptain ? 1 : 0),
        (AbilityTypes.SurvivalExperience, AbilityTypes.SurvivalGold, deeds => deeds.Survived ? 1 : 0),
    ];

    /// <summary>What <paramref name="worn"/> adds to <paramref name="paid"/>, the match's own pay, for <paramref name="deeds"/>.</summary>
    public static (ulong Experience, ulong Gold) Of(Earning paid, OptionList worn, MatchDeeds deeds)
    {
        ArgumentNullException.ThrowIfNull(worn);

        return (
            Share(paid.Experience, Kinds.Sum(kind => kind.Times(deeds) * PercentOf(kind.Experience))),
            Share(paid.Gold, Kinds.Sum(kind => kind.Times(deeds) * PercentOf(kind.Gold))));

        // As a decimal, 14.4 per cent is exactly that, where the float is a little less.
        decimal PercentOf(byte type) =>
            worn.Options.Where(option => option.Type == type).Sum(option => (decimal)Math.Clamp(option.Value, 0, HighestPercent));
    }

    private static ulong Share(uint paid, decimal percent) => (ulong)(paid * percent / 100);
}
