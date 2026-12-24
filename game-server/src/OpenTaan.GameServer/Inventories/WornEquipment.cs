using OpenTaan.Protocol.Items;

namespace OpenTaan.GameServer.Inventories;

/// <summary>The abilities of an item a character wears, for as long as the item lasts.</summary>
/// <param name="Options">The abilities.</param>
/// <param name="ExpiresAt">When the item expires, or null if it never does. It stays worn after, until its client asks about it.</param>
public readonly record struct WornAbilities(OptionList Options, DateTimeOffset? ExpiresAt);

/// <summary>What a character wears that has abilities of its own.</summary>
/// <param name="Items">The abilities of each such item, in the order of the parts they are worn as.</param>
public sealed record WornEquipment(IReadOnlyList<WornAbilities> Items)
{
    /// <summary>Nothing worn that has any abilities.</summary>
    public static WornEquipment None { get; } = new([]);

    /// <summary>The abilities of each such item, in the order of the parts they are worn as.</summary>
    public IReadOnlyList<WornAbilities> Items { get; } = Items ?? throw new ArgumentNullException(nameof(Items));

    /// <summary>
    /// The abilities of everything worn, put together as the client does. Those of an item
    /// that has expired are among them until it is taken away, as in the client.
    /// </summary>
    public OptionList Options => Together(Items);

    /// <summary>The abilities of everything worn that has not expired at <paramref name="now"/>.</summary>
    public OptionList OptionsAt(DateTimeOffset now) => Together(Items.Where(item => !InventoryRules.HasExpired(item.ExpiresAt, now)));

    /// <summary>Whether <paramref name="other"/> holds the same abilities, lasting as long, in the same order.</summary>
    public bool Equals(WornEquipment? other) => other is not null && Items.SequenceEqual(other.Items);

    /// <summary>A hash of every item's abilities, consistent with <see cref="Equals(WornEquipment)"/>.</summary>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var item in Items)
        {
            hash.Add(item);
        }

        return hash.ToHashCode();
    }

    private static OptionList Together(IEnumerable<WornAbilities> items) => new([.. items.SelectMany(item => item.Options.Options)]);
}
