using OpenTaan.Protocol.Items;

namespace OpenTaan.GameServer.Inventories;

/// <summary>A selected character's inventories as the client is sent them.</summary>
internal static class ClientInventory
{
    // The inventories that hold items, in the order the client is sent them when both
    // change: the equipment first, as it asks about them.
    private static readonly InventoryKind[] Holding = [InventoryKind.Equipment, InventoryKind.Items];

    /// <summary>Whether an inventory of <paramref name="kind"/> holds items, as the bingo inventory never does here.</summary>
    public static bool Holds(InventoryKind kind) => Holding.Contains(kind);

    /// <summary>
    /// What the character in <paramref name="characterSlot"/> is sent when the inventories
    /// in <paramref name="changed"/> change: each of them as it is now, among
    /// <paramref name="owned"/>, the equipment first.
    /// </summary>
    public static IEnumerable<PcUpdateInventory> UpdatesOf(
        int characterSlot, IEnumerable<StoredItem> owned, IReadOnlySet<InventoryKind> changed, ClientClock clock)
    {
        ArgumentNullException.ThrowIfNull(owned);
        ArgumentNullException.ThrowIfNull(changed);

        var items = owned.ToArray();
        return Holding.Where(changed.Contains)
            .Select(kind => new PcUpdateInventory((byte)characterSlot, Of(characterSlot, kind, items, clock)))
            .ToArray();
    }

    /// <summary>
    /// The <paramref name="kind"/> inventory of the character in <paramref name="characterSlot"/>,
    /// holding the items of <paramref name="owned"/> that are in it, by position.
    /// </summary>
    public static Inventory Of(int characterSlot, InventoryKind kind, IEnumerable<StoredItem> owned, ClientClock clock)
    {
        ArgumentNullException.ThrowIfNull(owned);
        ArgumentNullException.ThrowIfNull(clock);

        return new Inventory(
            InventoryTypeIds.Of(characterSlot, kind),
            Category: 0,
            SlotType: 0,
            [.. owned
                .Where(item => item.Place.Kind == kind)
                .OrderBy(item => item.Place.Position)
                .Select(item => new InventoryItem(
                    item.ItemUid,
                    item.Place.Position,
                    item.Details.ItemId,
                    item.Details.Quantity,
                    Field12: 0,
                    clock.ExpiryOf(item.Details.ExpiresAt),
                    item.Details.Variant1,
                    item.Details.Variant2,
                    item.Details.Variant3))]);
    }
}
