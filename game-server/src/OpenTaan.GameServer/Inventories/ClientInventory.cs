using OpenTaan.Protocol.Items;

namespace OpenTaan.GameServer.Inventories;

/// <summary>A selected character's inventories as the client is sent them.</summary>
internal static class ClientInventory
{
    // The inventories, in the order the client is sent them when more than one changes:
    // the equipment first, as it asks about them.
    private static readonly InventoryKind[] Sent = [InventoryKind.Equipment, InventoryKind.Items, InventoryKind.Bingo];

    /// <summary>
    /// Whether the client changes an inventory of <paramref name="kind"/> itself: moves its
    /// items, throws them away, uses them and looks for expired ones. It does in the
    /// equipment and the items page, and never in the bingo inventory, whose items it only
    /// lists, with no way to move or throw one away.
    /// </summary>
    public static bool ClientChanges(InventoryKind kind) => kind is InventoryKind.Equipment or InventoryKind.Items;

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
        return Sent.Where(changed.Contains)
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
                    item.Details.Variant3,
                    item.Details.Options))]);
    }
}
