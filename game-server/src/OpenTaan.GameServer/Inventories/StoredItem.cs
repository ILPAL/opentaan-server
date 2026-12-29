using OpenTaan.Protocol.Characters;
using OpenTaan.Protocol.Items;

namespace OpenTaan.GameServer.Inventories;

/// <summary>Where an item is: which of its owner's inventories, and its position there.</summary>
/// <param name="Kind">The inventory.</param>
/// <param name="Position">
/// Its position, from 0 to below <see cref="InventoryCapacity.Of"/> the inventory: in the
/// equipment, the part of the appearance the item is worn as.
/// </param>
public readonly record struct ItemPlace(InventoryKind Kind, byte Position);

/// <summary>What an item is, wherever it is: moving it changes none of this.</summary>
/// <param name="ItemId">What it is, looked up in the client's game data; never 0.</param>
/// <param name="Quantity">How many are stacked; at least 1.</param>
/// <param name="ExpiresAt">When it expires, to the second, or null if it never does.</param>
/// <param name="Variant1">The first variant, such as a colour, as an appearance's part has.</param>
/// <param name="Variant2">The second variant.</param>
/// <param name="Variant3">The third variant.</param>
/// <param name="Options">The abilities it was given for itself, such as a ring's, or null when it has none of its own.</param>
public readonly record struct ItemDetails(
    uint ItemId,
    ushort Quantity,
    DateTimeOffset? ExpiresAt,
    ushort Variant1,
    ushort Variant2,
    ushort Variant3,
    OptionList? Options = null)
{
    /// <summary>The part of an appearance it makes when it is worn.</summary>
    public AppearanceSlot AsPart => new(ItemId, Variant1, Variant2, Variant3);
}

/// <summary>An item a character owns.</summary>
/// <param name="ItemUid">The id the server gave it, which no other item of any character has; the client names it by this.</param>
/// <param name="Place">Where it is.</param>
/// <param name="Details">What it is.</param>
public readonly record struct StoredItem(ulong ItemUid, ItemPlace Place, ItemDetails Details);

/// <summary>An item to give a character.</summary>
/// <param name="ItemId">What it is; never 0.</param>
/// <param name="Quantity">How many; at least 1.</param>
/// <param name="Days">The days it lasts from when it is given, at least 1, or null if it never expires.</param>
/// <param name="WornAs">The part of the appearance to wear it as, or null to put it in <paramref name="Into"/>.</param>
/// <param name="Variant1">The first variant.</param>
/// <param name="Variant2">The second variant.</param>
/// <param name="Variant3">The third variant.</param>
/// <param name="Into">
/// The inventory it goes in when it is not worn: the items page, or the bingo inventory for
/// a bingo material, which is never worn and never expires.
/// </param>
/// <param name="ExpiresAt">When it expires, for an item that lasts until a time and not some days, or null.</param>
/// <param name="Options">The abilities it is given for itself, such as those <see cref="ItemAbilities"/> draws for a ring, or null for none.</param>
public readonly record struct ItemGrant(
    uint ItemId,
    ushort Quantity,
    ushort? Days,
    byte? WornAs,
    ushort Variant1,
    ushort Variant2,
    ushort Variant3,
    InventoryKind Into = InventoryKind.Items,
    DateTimeOffset? ExpiresAt = null,
    OptionList? Options = null);

/// <summary>An item as a client names it: by its id, where the client shows it and what it is.</summary>
/// <param name="ItemUid">The id the server gave it.</param>
/// <param name="Place">Where the client shows it.</param>
/// <param name="ItemId">What the client shows it is.</param>
public readonly record struct SeenItem(ulong ItemUid, ItemPlace Place, uint ItemId)
{
    /// <summary>Whether <paramref name="item"/> is this one, where the client shows it and as what.</summary>
    public bool Is(StoredItem item) => item.ItemUid == ItemUid && item.Place == Place && item.Details.ItemId == ItemId;
}

/// <summary>An item as a client names it to use it: by its id, the inventory it shows it in and what it is.</summary>
/// <remarks>The client names no position for an item it uses.</remarks>
/// <param name="ItemUid">The id the server gave it.</param>
/// <param name="Kind">The inventory the client shows it in.</param>
/// <param name="ItemId">What the client shows it is.</param>
public readonly record struct UsedItem(ulong ItemUid, InventoryKind Kind, uint ItemId)
{
    /// <summary>Whether <paramref name="item"/> is this one, in the inventory the client shows it in and as what.</summary>
    public bool Is(StoredItem item) => item.ItemUid == ItemUid && item.Place.Kind == Kind && item.Details.ItemId == ItemId;
}
