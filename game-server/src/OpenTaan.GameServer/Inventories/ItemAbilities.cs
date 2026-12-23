using OpenTaan.GameServer.DataSub;
using OpenTaan.Protocol.Items;

namespace OpenTaan.GameServer.Inventories;

/// <summary>Draws the abilities an item, such as a ring, is given for itself.</summary>
/// <remarks>
/// <para>
/// The client's item table holds an item's abilities in groups, and the text it shows for a
/// ring counts one ability to a group: an item is given one of each group, every ability of
/// the group as likely as another, and every value from its lowest to its highest as well.
/// A bracelet's or a necklace's groups each hold one ability of one value, so every one of
/// the same kind is given the same.
/// </para>
/// <para>
/// The last group of every ring in the client's table is empty, and nothing in the client
/// says what it stands for. An empty group is drawn from all the ring's other groups, among
/// the abilities it does not have yet, so that a ring has as many as its text says.
/// </para>
/// <para>
/// The client never draws them: it shows and applies those it is sent with the item.
/// </para>
/// </remarks>
public sealed class ItemAbilities(ItemTable items, Random random)
{
    /// <summary>New abilities for one item of <paramref name="itemId"/>, or null when such an item has none of its own.</summary>
    public OptionList? Roll(uint itemId)
    {
        if (items.Find(itemId)?.OptionGroups is not { } groups || groups.All(group => group.Count == 0))
        {
            return null;
        }

        var drawn = new List<ItemOption>(groups.Count);
        foreach (var group in groups.Where(group => group.Count > 0))
        {
            Draw(group);
        }

        OptionRange[] all = [.. groups.SelectMany(group => group)];
        foreach (var _ in groups.Where(group => group.Count == 0))
        {
            Draw(all);
        }

        return new OptionList(drawn);

        void Draw(IReadOnlyList<OptionRange> among)
        {
            OptionRange[] left = [.. among.Where(range => drawn.TrueForAll(option => option.Type != range.Type))];
            if (left.Length > 0)
            {
                var range = left[random.Next(left.Length)];
                drawn.Add(new ItemOption(range.Type, range.From + ((range.To - range.From) * random.NextSingle())));
            }
        }
    }

    /// <summary>
    /// New abilities for each of <paramref name="owned"/> that should have its own and has
    /// none, by the item's id: one given before this server gave such an item any, or while it knew no items.
    /// </summary>
    public IReadOnlyDictionary<ulong, OptionList> RollMissing(IEnumerable<StoredItem> owned)
    {
        ArgumentNullException.ThrowIfNull(owned);

        var missing = new Dictionary<ulong, OptionList>();
        foreach (var item in owned.Where(item => item.Details.Options is null))
        {
            if (Roll(item.Details.ItemId) is { } options)
            {
                missing.Add(item.ItemUid, options);
            }
        }

        return missing;
    }
}
