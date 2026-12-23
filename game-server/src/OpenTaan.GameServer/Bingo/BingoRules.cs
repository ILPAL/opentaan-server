using OpenTaan.GameServer.DataSub;

namespace OpenTaan.GameServer.Bingo;

/// <summary>The rules of owning a bingo card.</summary>
internal static class BingoRules
{
    /// <summary>The most bingo cards a character can have, as the client's message for one too many says.</summary>
    internal const int MostCards = 10;

    /// <summary>One of <paramref name="rewards"/>, each as likely as its weight is of all their weights together.</summary>
    /// <exception cref="ArgumentException">No reward has a weight, so none can be drawn.</exception>
    internal static BingoRewardDefinition Draw(IReadOnlyList<BingoRewardDefinition> rewards, Random random)
    {
        ArgumentNullException.ThrowIfNull(rewards);
        ArgumentNullException.ThrowIfNull(random);

        var weights = rewards.Sum(reward => (long)reward.Weight);
        if (weights == 0)
        {
            throw new ArgumentException("No reward has a weight.", nameof(rewards));
        }

        var drawn = random.NextInt64(weights);
        foreach (var reward in rewards)
        {
            if (drawn < reward.Weight)
            {
                return reward;
            }

            drawn -= reward.Weight;
        }

        throw new ArgumentOutOfRangeException(nameof(random), "It drew past the last reward.");
    }
}
