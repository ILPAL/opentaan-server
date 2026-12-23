using OpenTaan.GameServer.Bingo;
using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Inventories;
using OpenTaan.Protocol.Items;
using OpenTaan.Protocol.Bingo;

namespace OpenTaan.Tests.GameServer;

/// <summary>Drawing a bingo card's reward by weight, and when a card is complete. Every card and reward is invented.</summary>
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

    [Theory]
    [InlineData(3, "0 1 2", 1)]
    [InlineData(3, "2 5 8", 1)]
    [InlineData(3, "0 4 8", 1)]
    [InlineData(3, "2 4 6", 1)]
    [InlineData(3, "0 1 3 5 7 8", 0)]
    [InlineData(3, "1 2 3", 0)]
    [InlineData(3, "0 1 2 3 4 5 6 7 8", 8)]
    [InlineData(4, "4 5 6 7", 1)]
    [InlineData(4, "0 5 10 15", 1)]
    [InlineData(4, "3 6 9 12", 1)]
    [InlineData(4, "3 7 11 15 12 13 14", 2)]
    [InlineData(4, "0 1 2 4 5 6", 0)]
    [InlineData(5, "2 7 12 17 22", 1)]
    [InlineData(5, "0 6 12 18 24 4 8 16 20", 2)]
    [InlineData(5, "20 21 22 23", 0)]
    public void ACardIsCompleteOnceItHasAsManyFullLinesAsItTakes(int size, string filled, int lines)
    {
        byte[] cells = [.. filled.Split(' ').Select(byte.Parse)];
        var card = Card(size, _ => BingoCellKind.Material);

        for (var required = 1; required <= (2 * size) + 2; required++)
        {
            Assert.Equal(required <= lines, BingoRules.IsComplete(card with { RequiredLines = (byte)required }, cells));
        }
    }

    [Fact]
    public void AFreeCellCountsInALineWithoutBeingFilled()
    {
        var card = Card(3, position => position == 4 ? BingoCellKind.Free : BingoCellKind.Material);

        Assert.True(BingoRules.IsComplete(card, [3, 5]));
        Assert.False(BingoRules.IsComplete(card, [3]));
    }

    [Fact]
    public void ARingsCellHasToBeFullEvenOutsideEveryFullLine()
    {
        var card = Card(3, position => position == 8 ? BingoCellKind.Ring : BingoCellKind.Material);

        Assert.False(BingoRules.IsComplete(card, [0, 1, 2]));
        Assert.True(BingoRules.IsComplete(card, [0, 1, 2, 8]));
        Assert.False(BingoRules.IsComplete(card, [0, 1, 8]));
    }

    [Theory]
    [InlineData(0x1_0000_0007UL, true)]
    [InlineData(7UL, true)]
    [InlineData(0x2_0000_0007UL, false)]
    [InlineData(8UL, false)]
    public void AMaterialIsNamedByItsWholeIdOrByItsLow32BitsAlone(ulong named, bool isIt)
    {
        var owned = new StoredItem(0x1_0000_0007, new ItemPlace(InventoryKind.Items, 0), new ItemDetails(510_001, 1, null, 0, 0, 0));

        Assert.Equal(isIt, new BingoMaterial(named, InventoryKind.Items, 510_001).Is(owned));
    }

    private static BingoCardDefinition Card(int size, Func<int, BingoCellKind> kindOf) => new(
        1,
        (byte)size,
        RequiredLines: 1,
        [.. Enumerable.Range(0, size * size).Select(position => kindOf(position) == BingoCellKind.Free
            ? new BingoCellDefinition((byte)position, BingoCellKind.Free, 0, 0, 0)
            : new BingoCellDefinition((byte)position, kindOf(position), 1, 500_001, 1))],
        [Reward(1, 1)]);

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
