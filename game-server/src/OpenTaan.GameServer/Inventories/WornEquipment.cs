using OpenTaan.Protocol.Items;

namespace OpenTaan.GameServer.Inventories;

/// <summary>An item a character wears, for as long as the item lasts.</summary>
/// <param name="ItemId">What it is, in the client's game data.</param>
/// <param name="Options">The abilities of its own, or null when it has none.</param>
/// <param name="ExpiresAt">When it expires, or null if it never does. It stays worn after, until its client asks about it.</param>
public readonly record struct WornItem(uint ItemId, OptionList? Options, DateTimeOffset? ExpiresAt);

/// <summary>What a character wears, as far as it counts for anything but its look.</summary>
/// <remarks>
/// An item worn as a part it is not made for is not here, so it gives nothing. The server lets
/// no item be worn so; one can only be left from before it checked.
/// </remarks>
/// <param name="Items">Each item, in the order of the parts they are worn as.</param>
public sealed record WornEquipment(IReadOnlyList<WornItem> Items)
{
    /// <summary>Nothing worn.</summary>
    public static WornEquipment None { get; } = new([]);

    /// <summary>Each item, in the order of the parts they are worn as.</summary>
    public IReadOnlyList<WornItem> Items { get; } = Items ?? throw new ArgumentNullException(nameof(Items));

    /// <summary>
    /// The abilities of every item worn, put together as the client does. Those of an item
    /// that has expired are among them until it is taken away, as in the client. What the
    /// items give as a set is not: see <see cref="SetBonuses.AbilitiesOf"/>.
    /// </summary>
    public OptionList Options => Together(Items);

    /// <summary>The abilities of every item worn that has not expired at <paramref name="now"/>.</summary>
    public OptionList OptionsAt(DateTimeOffset now) => Together(Items.Where(item => !InventoryRules.HasExpired(item.ExpiresAt, now)));

    /// <summary>Whether <paramref name="other"/> holds the same items, with the same abilities and lasting as long, in the same order.</summary>
    public bool Equals(WornEquipment? other) => other is not null && Items.SequenceEqual(other.Items);

    /// <summary>A hash of every item, consistent with <see cref="Equals(WornEquipment)"/>.</summary>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var item in Items)
        {
            hash.Add(item);
        }

        return hash.ToHashCode();
    }

    private static OptionList Together(IEnumerable<WornItem> items) => new([.. items.SelectMany(item => item.Options?.Options ?? [])]);
}
