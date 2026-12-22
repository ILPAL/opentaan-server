using OpenTaan.Protocol.Items;

namespace OpenTaan.GameServer.Inventories;

/// <summary>A selected character's inventories as the client is sent them.</summary>
internal static class ClientInventory
{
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
