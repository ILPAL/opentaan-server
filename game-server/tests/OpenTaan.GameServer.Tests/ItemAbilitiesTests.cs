using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Inventories;
using OpenTaan.Protocol.Items;

namespace OpenTaan.Tests.GameServer;

/// <summary>The abilities drawn for a ring. Every item is invented.</summary>
public sealed class ItemAbilitiesTests
{
    private const uint Diamond = 525_004;
    private const uint Small = 525_005;
    private const uint Blank = 525_006;
    private const uint Bracelet = 524_001;
    private const uint Hat = 510_001;
    private const int Rolls = 12_000;

    private static readonly OptionRange[] First = [new(7, 5, 25), new(9, -5, -25)];
    private static readonly OptionRange[] Second = [new(32, 3, 12), new(33, 3, 12), new(34, 3, 12)];

    private static readonly ItemTable Items = new(
    [
        new ItemDefinition(Diamond, (ItemType)25, [First, Second, []]),
        new ItemDefinition(Small, (ItemType)25, [[new OptionRange(13, 0.01f, 0.03f)], []]),
        new ItemDefinition(Blank, (ItemType)25, [[]]),
        new ItemDefinition(Bracelet, (ItemType)24, [[new OptionRange(100, 4.8f, 4.8f)], [new OptionRange(101, 4, 4)]]),
        new ItemDefinition(Hat, (ItemType)12),
    ]);

    [Fact]
    public void ARingIsGivenOneAbilityOfEachGroupAndForAnEmptyOneAnotherItDoesNotHave()
    {
        var abilities = new ItemAbilities(Items, new Random(1));

        for (var roll = 0; roll < Rolls; roll++)
        {
            var options = abilities.Roll(Diamond)!.Options;

            Assert.Equal(3, options.Count);
            Assert.Contains(options[0].Type, First.Select(range => range.Type));
            Assert.Contains(options[1].Type, Second.Select(range => range.Type));
            Assert.Distinct(options.Select(option => option.Type));
            Assert.All(options, option =>
            {
                var range = First.Concat(Second).Single(range => range.Type == option.Type);
                Assert.InRange(option.Value, Math.Min(range.From, range.To), Math.Max(range.From, range.To));
            });
        }
    }

    [Fact]
    public void EveryAbilityOfAGroupAndEveryValueIsAsLikelyAsAnother()
    {
        var abilities = new ItemAbilities(Items, new Random(2));
        var rolled = Enumerable.Range(0, Rolls).Select(_ => abilities.Roll(Diamond)!.Options).ToArray();

        // Within a tenth of an equal share, which so many rolls miss by chance less than once in a million.
        AssertEven(rolled.Select(options => options[0].Type), 2);
        AssertEven(rolled.Select(options => options[1].Type), 3);
        AssertEven(rolled.Select(options => (int)((options[1].Value - 3) / 3)), 3);

        // Of the five abilities, the two drawn first are no longer there: each of the three left is as likely.
        AssertEven(rolled.Where(options => options[0].Type == 7 && options[1].Type == 32).Select(options => options[2].Type), 3, tolerance: 0.2);

        static void AssertEven<T>(IEnumerable<T> drawn, int kinds, double tolerance = 0.1)
            where T : notnull
        {
            var counts = drawn.CountBy(value => value).Select(count => count.Value).ToArray();
            Assert.Equal(kinds, counts.Length);
            var share = counts.Sum() / (double)kinds;
            Assert.All(counts, count => Assert.InRange(count, share * (1 - tolerance), share * (1 + tolerance)));
        }
    }

    [Fact]
    public void ARingWithNoAbilityLeftForItsEmptyGroupGoesWithoutOne()
    {
        var option = Assert.Single(new ItemAbilities(Items, new Random(3)).Roll(Small)!.Options);

        Assert.Equal(13, option.Type);
        Assert.InRange(option.Value, 0.01f, 0.03f);
    }

    [Fact]
    public void AnItemWhoseGroupsHoldOneAbilityOfOneValueIsAlwaysGivenExactlyThose()
    {
        var abilities = new ItemAbilities(Items, new Random(6));

        Assert.All(Enumerable.Range(0, 1000), _ =>
            Assert.Equal(new OptionList([new ItemOption(100, 4.8f), new ItemOption(101, 4)]), abilities.Roll(Bracelet)));
    }

    [Theory]
    [InlineData(Hat)]
    [InlineData(Blank)]
    [InlineData(1u)]
    public void AnItemWithNoAbilitiesToDrawIsGivenNone(uint itemId)
    {
        Assert.Null(new ItemAbilities(Items, new Random(4)).Roll(itemId));
    }

    [Fact]
    public void OnlyItemsThatShouldHaveAbilitiesAndHaveNoneAreMissingThem()
    {
        StoredItem Owned(ulong uid, uint itemId, OptionList? options = null) =>
            new(uid, new ItemPlace(InventoryKind.Items, (byte)uid), new ItemDetails(itemId, 1, null, 0, 0, 0, options));

        var missing = new ItemAbilities(Items, new Random(5)).RollMissing(
            [Owned(1, Hat), Owned(2, Diamond), Owned(3, Diamond, new OptionList([new ItemOption(7, 5)])), Owned(4, Small), Owned(5, Blank)]);

        Assert.Equal([2ul, 4ul], missing.Keys.Order());
        Assert.Equal(3, missing[2].Options.Count);
    }
}
