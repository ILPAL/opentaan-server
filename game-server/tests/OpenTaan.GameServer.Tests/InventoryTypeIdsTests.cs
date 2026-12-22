using OpenTaan.GameServer.Inventories;

namespace OpenTaan.Tests.GameServer;

/// <summary>The type ids a selected character's inventories are given, and what a type id says of its inventory.</summary>
public sealed class InventoryTypeIdsTests
{
    [Fact]
    public void ATypeIdSaysTheSlotAndKindOfTheInventoryItWasGiven()
    {
        foreach (var slot in new[] { 0, 1, 2, 7 })
        {
            foreach (var kind in Enum.GetValues<InventoryKind>())
            {
                Assert.Equal((slot, kind), InventoryTypeIds.Find(InventoryTypeIds.Of(slot, kind)));
            }
        }
    }

    [Fact]
    public void TheTypeIdsOfTheSlotsFollowOneAnotherFromOne()
    {
        Assert.Equal(
            [1u, 2u, 3u, 4u, 5u, 6u],
            new[] { 0, 1 }.SelectMany(slot => Enum.GetValues<InventoryKind>().Select(kind => InventoryTypeIds.Of(slot, kind))));
    }

    [Fact]
    public void NoInventoryHasTypeIdZeroAndTheLastTypeIdIsOneOfAFarSlot()
    {
        Assert.Null(InventoryTypeIds.Find(0));
        Assert.Equal((1_431_655_764, InventoryKind.Equipment), InventoryTypeIds.Find(uint.MaxValue - 2));
        Assert.Equal((1_431_655_764, InventoryKind.Bingo), InventoryTypeIds.Find(uint.MaxValue));
    }
}
