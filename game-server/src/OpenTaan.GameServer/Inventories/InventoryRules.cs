using OpenTaan.Protocol.Characters;
using OpenTaan.Protocol.Items;

namespace OpenTaan.GameServer.Inventories;

/// <summary>Where granted and moved items go, what using one leaves, and how what a character wears changes its look: the rules every store applies.</summary>
internal static class InventoryRules
{
    /// <summary>
    /// The first moment no item may expire at or after. The client counts days in 16 bits
    /// from 1 January 1900, which last until 6 June 2079; this leaves days to spare for the
    /// clock the server shows times in. The schema checks the same bound.
    /// </summary>
    internal static readonly DateTimeOffset LastExpiry = new(2079, 6, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>The most soul points an item may bring a character to. What a match pays is not held to it.</summary>
    internal const uint MostSoulPoints = 10_000;

    /// <summary>
    /// Where <paramref name="grants"/> go among <paramref name="owned"/>, in the order given, or
    /// null if they do not all fit. An item worn as a part takes it, and the item there moves
    /// to the lowest free position of the items page. A bingo material joins the stack of the
    /// same item in the bingo inventory, or takes its lowest free position. Any other item
    /// joins a stack of the same item on the items page, if it stacks, or takes that position.
    /// </summary>
    /// <remarks>
    /// <para>
    /// An item on the items page stacks when more than one of it is given at once and it
    /// never expires: it then joins the stack lowest on the page that has the same item, the
    /// same variants, no expiry and room for it in 16 bits. The server has no table of the
    /// items the client stacks, and an item given one at a time, such as one to wear, is
    /// kept alone.
    /// </para>
    /// <para>
    /// A bingo material always joins the stack of the same item, as the client counts each
    /// material in one: it does not fit when that stack has no room for it in 16 bits.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">A grant is of no item, of none of it, or one no inventory can hold.</exception>
    internal static Placement? Place(IReadOnlyList<StoredItem> owned, IReadOnlyList<ItemGrant> grants, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(owned);
        ArgumentNullException.ThrowIfNull(grants);

        var items = owned.Select(item => (Uid: (ulong?)item.ItemUid, item.Place, item.Details)).ToList();
        foreach (var grant in grants)
        {
            var details = DetailsOf(grant, now);
            ItemPlace place;
            if (grant.WornAs is { } part)
            {
                place = new ItemPlace(InventoryKind.Equipment, part);
                var worn = items.FindIndex(item => item.Place == place);
                if (worn >= 0)
                {
                    if (FreePosition(items, InventoryKind.Items) is not { } free)
                    {
                        return null;
                    }

                    items[worn] = items[worn] with { Place = free };
                }
            }
            else if (grant.Into == InventoryKind.Bingo)
            {
                var stack = items.FindIndex(item => item.Place.Kind == InventoryKind.Bingo && item.Details with { Quantity = details.Quantity } == details);
                if (stack >= 0)
                {
                    if (items[stack].Details.Quantity + details.Quantity > ushort.MaxValue)
                    {
                        return null;
                    }

                    items[stack] = items[stack] with
                    {
                        Details = items[stack].Details with { Quantity = (ushort)(items[stack].Details.Quantity + details.Quantity) },
                    };
                    continue;
                }

                if (FreePosition(items, InventoryKind.Bingo) is not { } free)
                {
                    return null;
                }

                place = free;
            }
            else if (StackFor(items, details) is { } stack)
            {
                items[stack] = items[stack] with
                {
                    Details = items[stack].Details with { Quantity = (ushort)(items[stack].Details.Quantity + details.Quantity) },
                };
                continue;
            }
            else if (FreePosition(items, InventoryKind.Items) is { } free)
            {
                place = free;
            }
            else
            {
                return null;
            }

            items.Add((null, place, details));
        }

        return PlacementOf(owned, items);
    }

    /// <summary>
    /// How <paramref name="owned"/> changes when <paramref name="item"/> moves to
    /// <paramref name="destination"/>, or null if the items are not as the client sees them:
    /// the item is not where it shows it, or as what, or the destination does not hold the
    /// item <paramref name="destinationItemId"/> names, 0 for none. The item there, if any,
    /// takes the moved item's place. An item moved to where it is changes nothing.
    /// </summary>
    /// <remarks>
    /// A move never joins two stacks: the client shows no way to, and the two swap instead.
    /// Which items may be worn as which part is checked before: see <see cref="ItemTable.IsWornAs"/>.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">A place is one no inventory has.</exception>
    internal static Placement? Move(IReadOnlyList<StoredItem> owned, SeenItem item, ItemPlace destination, uint destinationItemId)
    {
        ArgumentNullException.ThrowIfNull(owned);
        CheckPlace(item.Place, nameof(item));
        CheckPlace(destination, nameof(destination));

        var items = owned.Select(stored => (Uid: (ulong?)stored.ItemUid, stored.Place, stored.Details)).ToList();
        var moving = Enumerable.Range(0, owned.Count).FirstOrDefault(index => item.Is(owned[index]), -1);
        var there = items.FindIndex(stored => stored.Place == destination);
        if (moving < 0 || (there < 0 ? 0 : items[there].Details.ItemId) != destinationItemId)
        {
            return null;
        }

        if (there >= 0)
        {
            items[there] = items[there] with { Place = item.Place };
        }

        items[moving] = items[moving] with { Place = destination };
        return PlacementOf(owned, items);
    }

    /// <summary>The stack among <paramref name="owned"/> that <paramref name="item"/> names, as the client sees it, or null if none is.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The place is one no inventory has.</exception>
    internal static StoredItem? Drop(IReadOnlyList<StoredItem> owned, SeenItem item)
    {
        ArgumentNullException.ThrowIfNull(owned);
        CheckPlace(item.Place, nameof(item));

        return owned.Where(item.Is).Select(stored => (StoredItem?)stored).SingleOrDefault();
    }

    /// <summary>
    /// How using one of the stack <paramref name="item"/> names among <paramref name="owned"/>
    /// leaves it, or null if the character owns no such stack: using an item takes one of
    /// it, and a stack of one goes.
    /// </summary>
    internal static ItemUse? Use(IReadOnlyList<StoredItem> owned, UsedItem item)
    {
        ArgumentNullException.ThrowIfNull(owned);

        return owned.Where(item.Is).Select(stored => (ItemUse?)new ItemUse(stored)).SingleOrDefault();
    }

    /// <summary>
    /// The soul points a character that has <paramref name="balance"/> of them has once an item
    /// gives it <paramref name="points"/> more, or null if they do not all fit under
    /// <see cref="MostSoulPoints"/>: the client does not use an item that would go past it.
    /// </summary>
    internal static uint? WithSoulPoints(uint balance, uint points) =>
        (ulong)balance + points <= MostSoulPoints ? balance + points : null;

    /// <summary>Whether <paramref name="item"/> has expired by <paramref name="now"/>: it expires at the moment its expiry names.</summary>
    internal static bool HasExpired(ItemDetails item, DateTimeOffset now) => HasExpired(item.ExpiresAt, now);

    /// <summary>Whether what lasts until <paramref name="expiresAt"/>, or forever, has expired at <paramref name="now"/>.</summary>
    internal static bool HasExpired(DateTimeOffset? expiresAt, DateTimeOffset now) => expiresAt <= now;

    /// <summary>The parts the equipment among <paramref name="owned"/> dresses, with no item where a part has none worn.</summary>
    internal static AppearanceSlot[] Equipment(IEnumerable<StoredItem> owned)
    {
        ArgumentNullException.ThrowIfNull(owned);

        var parts = new AppearanceSlot[AppearanceSlot.Count];
        foreach (var item in owned.Where(item => item.Place.Kind == InventoryKind.Equipment))
        {
            parts[item.Place.Position] = item.Details.AsPart;
        }

        return parts;
    }

    /// <summary>
    /// The equipment among <paramref name="owned"/>, in the order of the parts it is worn as,
    /// without any item worn as a part that <paramref name="itemTable"/> says it is not made for.
    /// </summary>
    internal static WornEquipment WornOf(IEnumerable<StoredItem> owned, ItemTable itemTable)
    {
        ArgumentNullException.ThrowIfNull(owned);
        ArgumentNullException.ThrowIfNull(itemTable);

        return new(
        [
            .. owned
                .Where(item => item.Place.Kind == InventoryKind.Equipment && itemTable.IsWornAs(item.Details.ItemId, item.Place.Position))
                .OrderBy(item => item.Place.Position)
                .Select(item => new WornItem(item.Details.ItemId, item.Details.Options, item.Details.ExpiresAt)),
        ]);
    }

    /// <summary>
    /// How a character looks: the parts it was created with, and over each of them the
    /// item its <paramref name="equipment"/> wears there, if any.
    /// </summary>
    /// <remarks>
    /// The parts it was created with are not items: the client shows them nowhere in the
    /// inventories, and a new character's equipment is empty. Wearing an item covers one
    /// for as long as it is worn.
    /// </remarks>
    internal static AppearanceSlot[] Look(IReadOnlyList<AppearanceSlot> creatorParts, IReadOnlyList<AppearanceSlot> equipment)
    {
        ArgumentNullException.ThrowIfNull(creatorParts);
        ArgumentNullException.ThrowIfNull(equipment);

        return [.. creatorParts.Select((part, index) => equipment[index] == default ? part : equipment[index])];
    }

    // What changes from owned to items, the same items after a change: those with no id
    // are new. An inventory changes when an item is added to it, leaves it, comes to it or
    // moves in it, or a stack in it grows.
    private static Placement PlacementOf(IReadOnlyList<StoredItem> owned, List<(ulong? Uid, ItemPlace Place, ItemDetails Details)> items)
    {
        var was = owned.ToDictionary(item => item.ItemUid);
        NewItem[] added = [.. items.Where(item => item.Uid is null).Select(item => new NewItem(item.Place, item.Details))];
        ItemMove[] moved = [.. items.Where(item => item.Uid is { } uid && was[uid].Place != item.Place)
            .Select(item => new ItemMove(item.Uid!.Value, item.Place))];
        ItemMerge[] merged = [.. items.Where(item => item.Uid is { } uid && was[uid].Details.Quantity != item.Details.Quantity)
            .Select(item => new ItemMerge(item.Uid!.Value, item.Details.Quantity))];
        var changed = added.Select(item => item.Place.Kind)
            .Concat(moved.SelectMany(move => new[] { was[move.ItemUid].Place.Kind, move.To.Kind }))
            .Concat(merged.Select(merge => was[merge.ItemUid].Place.Kind))
            .ToHashSet();
        return new Placement(added, moved, merged, changed);
    }

    private static void CheckPlace(ItemPlace place, string parameterName)
    {
        // Of refuses an inventory this server keeps no items in.
        if (place.Position >= InventoryCapacity.Of(place.Kind))
        {
            throw new ArgumentOutOfRangeException(parameterName, place, $"The inventory has {InventoryCapacity.Of(place.Kind)} positions, from 0.");
        }
    }

    private static ItemDetails DetailsOf(ItemGrant grant, DateTimeOffset now)
    {
        if (grant.ItemId == 0 || grant.Quantity == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(grant), grant, "A grant gives at least one of an item.");
        }

        if (grant.WornAs >= InventoryCapacity.Of(InventoryKind.Equipment))
        {
            throw new ArgumentOutOfRangeException(nameof(grant), grant, $"An appearance has {AppearanceSlot.Count} parts, from 0.");
        }

        if (grant.Into is not (InventoryKind.Items or InventoryKind.Bingo)
            || (grant.Into == InventoryKind.Bingo && (grant.WornAs is not null || grant.Days is not null || grant.ExpiresAt is not null)))
        {
            throw new ArgumentOutOfRangeException(nameof(grant), grant, "An item not worn goes on the items page, or in the bingo inventory as a bingo material, which is never worn and never expires.");
        }

        var expiresAt = ExpiryOf(grant, now);
        return expiresAt >= LastExpiry
            ? throw new ArgumentOutOfRangeException(nameof(grant), grant, "The client cannot show a day that far ahead.")
            : new ItemDetails(grant.ItemId, grant.Quantity, expiresAt, grant.Variant1, grant.Variant2, grant.Variant3, grant.Options);
    }

    /// <summary>When an item given by <paramref name="grant"/> at <paramref name="now"/> expires, to the second as every store keeps it, or null if it never does.</summary>
    /// <exception cref="ArgumentOutOfRangeException">It lasts no days.</exception>
    internal static DateTimeOffset? ExpiryOf(ItemGrant grant, DateTimeOffset now) => grant.Days switch
    {
        null => grant.ExpiresAt is { } expiry ? ToTheSecond(expiry) : null,
        0 => throw new ArgumentOutOfRangeException(nameof(grant), grant, "An item that expires lasts at least a day."),
        { } days => ToTheSecond(now).AddDays(days),
    };

    private static DateTimeOffset ToTheSecond(DateTimeOffset time) => DateTimeOffset.FromUnixTimeSeconds(time.ToUnixTimeSeconds());

    // The stack lowest on the items page that an item given with these details joins, if
    // it stacks at all.
    private static int? StackFor(List<(ulong? Uid, ItemPlace Place, ItemDetails Details)> items, ItemDetails details)
    {
        if (details.Quantity <= 1 || details.ExpiresAt is not null)
        {
            return null;
        }

        var stacks = items
            .Select((item, index) => (item, index))
            .Where(entry => entry.item.Place.Kind == InventoryKind.Items
                && entry.item.Details with { Quantity = details.Quantity } == details
                && entry.item.Details.Quantity + details.Quantity <= ushort.MaxValue)
            .OrderBy(entry => entry.item.Place.Position)
            .Select(entry => (int?)entry.index);
        return stacks.FirstOrDefault();
    }

    private static ItemPlace? FreePosition(List<(ulong? Uid, ItemPlace Place, ItemDetails Details)> items, InventoryKind kind)
    {
        var taken = items.Where(item => item.Place.Kind == kind).Select(item => item.Place.Position).ToHashSet();
        for (var position = 0; position < InventoryCapacity.Of(kind); position++)
        {
            if (!taken.Contains((byte)position))
            {
                return new ItemPlace(kind, (byte)position);
            }
        }

        return null;
    }
}

/// <summary>Where a grant's items go: the new items, the items already owned that move to make room, and the stacks they join.</summary>
/// <param name="Added">The new items, each with its place.</param>
/// <param name="Moved">The items already owned that move, each to its new place.</param>
/// <param name="Merged">The stacks already owned that items join, each with its new quantity.</param>
/// <param name="Changed">The inventories that change.</param>
internal sealed record Placement(
    IReadOnlyList<NewItem> Added,
    IReadOnlyList<ItemMove> Moved,
    IReadOnlyList<ItemMerge> Merged,
    IReadOnlySet<InventoryKind> Changed);

/// <summary>A stack some of which are used, and how many of it are left.</summary>
/// <param name="Item">The stack.</param>
/// <param name="Taken">How many are used, at most as many as it holds.</param>
internal readonly record struct ItemUse(StoredItem Item, ushort Taken = 1)
{
    /// <summary>How many of the stack are left: none when it goes.</summary>
    public ushort Left => (ushort)(Item.Details.Quantity - Taken);
}

/// <summary>An item to add, where it goes.</summary>
internal readonly record struct NewItem(ItemPlace Place, ItemDetails Details);

/// <summary>An item already owned, and where it moves to.</summary>
internal readonly record struct ItemMove(ulong ItemUid, ItemPlace To);

/// <summary>A stack already owned, and how many it holds once items join it.</summary>
internal readonly record struct ItemMerge(ulong ItemUid, ushort Quantity);
