using OpenTaan.GameServer.Bingo;
using OpenTaan.GameServer.DataSub;
using OpenTaan.Protocol.Bingo;

namespace OpenTaan.Tests.GameServer;

/// <summary>Drawing a bingo card's reward by weight. Every reward is invented.</summary>
public sealed class BingoRulesTests
{
    [Fact]
    public void ARewardIsDrawnAsOftenAsItsWeightIsOfAllTheWeights()
    {
        var rewards = new[] { Reward(1, 0), Reward(2, 3), Reward(3, 0), Reward(4, 2), Reward(5, 0) };

        var drawn = Enumerable.Range(0, 5).Select(value => BingoRules.Draw(rewards, new Drawing(value, expectedBelow: 5)).ItemIdOrAmount);

        Assert.Equal([2u, 2u, 2u, 4u, 4u], drawn);
    }

    [Fact]
    public void WeightsThatTogetherPass32BitsAreDrawnFrom()
    {
        var rewards = new[] { Reward(1, uint.MaxValue), Reward(2, uint.MaxValue) };

        Assert.Equal(1u, BingoRules.Draw(rewards, new Drawing(uint.MaxValue - 1L, 2L * uint.MaxValue)).ItemIdOrAmount);
        Assert.Equal(2u, BingoRules.Draw(rewards, new Drawing(uint.MaxValue, 2L * uint.MaxValue)).ItemIdOrAmount);
    }

    [Fact]
    public void NothingIsDrawnWhenNoRewardHasAWeight()
    {
        Assert.Throws<ArgumentException>(() => BingoRules.Draw([Reward(1, 0)], new Random(1)));
    }

    private static BingoRewardDefinition Reward(uint amount, uint weight) => new(BingoRewardKind.Gold, amount, weight, 0, 0, 0, 0);

    // Draws one value, and fails the test if asked for one out of another number of them.
    private sealed class Drawing(long value, long expectedBelow) : Random
    {
        public override long NextInt64(long maxValue)
        {
            Assert.Equal(expectedBelow, maxValue);
            return value;
        }
    }
}
