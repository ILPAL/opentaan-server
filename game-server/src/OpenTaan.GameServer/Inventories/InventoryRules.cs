using OpenTaan.Protocol.Characters;

namespace OpenTaan.GameServer.Inventories;

/// <summary>Where granted items go, and how what a character wears changes its look: the rules every store applies.</summary>
internal static class InventoryRules
{
    /// <summary>
    /// The first moment no item may expire at or after. The client counts days in 16 bits
    /// from 1 January 1900, which last until 6 June 2079; this leaves days to spare for the
    /// clock the server shows times in. The schema checks the same bound.
    /// </summary>
    internal static readonly DateTimeOffset LastExpiry = new(2079, 6, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// Where <paramref name="grants"/> go among <paramref name="owned"/>, in the order given, or
    /// null if they do not all fit. An item worn as a part takes it, and the item there moves
    /// to the lowest free position of the items page; any other item takes that position.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">A grant is of no item, of none of it, or one no inventory can hold.</exception>
    internal static Placement? Place(IReadOnlyList<StoredItem> owned, IReadOnlyList<ItemGrant> grants, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(owned);
        ArgumentNullException.ThrowIfNull(grants);

        // Expiries are kept to the second, so that every store reads back the time it was given.
        var grantedAt = DateTimeOffset.FromUnixTimeSeconds(now.ToUnixTimeSeconds());
        var items = owned.Select(item => (Uid: (ulong?)item.ItemUid, item.Place, item.Details)).ToList();
        foreach (var grant in grants)
        {
            var details = DetailsOf(grant, grantedAt);
            ItemPlace place;
            if (grant.WornAs is { } part)
            {
                place = new ItemPlace(InventoryKind.Equipment, part);
                var worn = items.FindIndex(item => item.Place == place);
                if (worn >= 0)
                {
                    if (FreeItemsPosition(items) is not { } free)
                    {
                        return null;
                    }

                    items[worn] = items[worn] with { Place = free };
                }
            }
            else if (FreeItemsPosition(items) is { } free)
            {
                place = free;
            }
            else
            {
                return null;
            }

            items.Add((null, place, details));
        }

        var was = owned.ToDictionary(item => item.ItemUid, item => item.Place);
        NewItem[] added = [.. items.Where(item => item.Uid is null).Select(item => new NewItem(item.Place, item.Details))];
        ItemMove[] moved = [.. items.Where(item => item.Uid is { } uid && was[uid] != item.Place)
            .Select(item => new ItemMove(item.Uid!.Value, item.Place))];
        var changed = added.Select(item => item.Place.Kind)
            .Concat(moved.SelectMany(move => new[] { was[move.ItemUid].Kind, move.To.Kind }))
            .ToHashSet();
        return new Placement(added, moved, changed);
    }

    /// <summary>Whether <paramref name="item"/> has expired by <paramref name="now"/>: it expires at the moment its expiry names.</summary>
    internal static bool HasExpired(ItemDetails item, DateTimeOffset now) => item.ExpiresAt <= now;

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

    private static ItemDetails DetailsOf(ItemGrant grant, DateTimeOffset grantedAt)
    {
        if (grant.ItemId == 0 || grant.Quantity == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(grant), grant, "A grant gives at least one of an item.");
        }

        if (grant.WornAs >= InventoryCapacity.Of(InventoryKind.Equipment))
        {
            throw new ArgumentOutOfRangeException(nameof(grant), grant, $"An appearance has {AppearanceSlot.Count} parts, from 0.");
        }

        DateTimeOffset? expiresAt = grant.Days switch
        {
            null => null,
            0 => throw new ArgumentOutOfRangeException(nameof(grant), grant, "An item that expires lasts at least a day."),
            { } days => grantedAt.AddDays(days),
        };
        return expiresAt >= LastExpiry
            ? throw new ArgumentOutOfRangeException(nameof(grant), grant, "The client cannot show a day that far ahead.")
            : new ItemDetails(grant.ItemId, grant.Quantity, expiresAt, grant.Variant1, grant.Variant2, grant.Variant3);
    }

    private static ItemPlace? FreeItemsPosition(List<(ulong? Uid, ItemPlace Place, ItemDetails Details)> items)
    {
        var taken = items.Where(item => item.Place.Kind == InventoryKind.Items).Select(item => item.Place.Position).ToHashSet();
        for (var position = 0; position < InventoryCapacity.Of(InventoryKind.Items); position++)
        {
            if (!taken.Contains((byte)position))
            {
                return new ItemPlace(InventoryKind.Items, (byte)position);
            }
        }

        return null;
    }
}

/// <summary>Where a grant's items go, and which items already owned move to make room.</summary>
/// <param name="Added">The new items, each with its place.</param>
/// <param name="Moved">The items already owned that move, each to its new place.</param>
/// <param name="Changed">The inventories that change.</param>
internal sealed record Placement(IReadOnlyList<NewItem> Added, IReadOnlyList<ItemMove> Moved, IReadOnlySet<InventoryKind> Changed);

/// <summary>An item to add, where it goes.</summary>
internal readonly record struct NewItem(ItemPlace Place, ItemDetails Details);

/// <summary>An item already owned, and where it moves to.</summary>
internal readonly record struct ItemMove(ulong ItemUid, ItemPlace To);
