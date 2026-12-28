using OpenTaan.GameServer.DataSub;
using OpenTaan.Protocol.Items;

namespace OpenTaan.GameServer.Inventories;

/// <summary>What wearing a set of clothes gives, as the client has it in its own game data.</summary>
/// <remarks>
/// <para>
/// A set is not one costume: any clothes of one <see cref="ItemCategory"/> make it, and more
/// of them give more of its bonuses. The bonuses come from a file whoever runs the server
/// keeps beside it, named by <see cref="ItemOptions.SetBonusesFile"/>; without one there are
/// none.
/// </para>
/// <para>
/// The client works out the bonuses of its own characters alone, for what they do to a shot
/// of theirs. Everything else, such as how far a character walks, it reads off the abilities
/// a room's slot is sent, so they must be among those.
/// </para>
/// </remarks>
public sealed class SetBonuses
{
    // The categories that make a set, in the order the client puts their bonuses together,
    // and how many pieces each of a set's bonuses takes, in the order of the bonuses. These
    // are in the client's code and not in its table; a bonus past them is never given.
    private static readonly (ItemCategory Category, int[] Pieces)[] Kinds =
    [
        (ItemCategory.Normal, [1, 2, 3, 4, 5, 6]),
        (ItemCategory.Premium, [1, 2, 2, 3, 4, 4]),
    ];

    private readonly Dictionary<ItemCategory, IReadOnlyList<ItemOption>> _sets;
    private readonly ItemTable _items;

    /// <summary>The bonuses of <paramref name="sets"/>, made of the clothes <paramref name="items"/> says are of their categories.</summary>
    /// <exception cref="ArgumentException">There are no sets, two are of one category, or a bonus's value is not a number.</exception>
    public SetBonuses(IReadOnlyList<OptionSetDefinition> sets, ItemTable items)
    {
        ArgumentNullException.ThrowIfNull(sets);
        ArgumentNullException.ThrowIfNull(items);
        if (sets.Count == 0)
        {
            throw new ArgumentException("A table of set bonuses must hold at least one set.", nameof(sets));
        }

        _items = items;
        _sets = [];
        foreach (var set in sets)
        {
            if (set.ValueProblem is { } problem)
            {
                throw new ArgumentException($"The table is refused: {problem}.", nameof(sets));
            }

            if (!_sets.TryAdd(set.Category, [.. set.Bonuses.Select(bonus => new ItemOption(bonus.Type, bonus.Value))]))
            {
                throw new ArgumentException($"Two sets are of category {(byte)set.Category}.", nameof(sets));
            }
        }
    }

    private SetBonuses()
    {
        _items = ItemTable.None;
        _sets = [];
    }

    /// <summary>The sets of a server with no file of them: there are none.</summary>
    public static SetBonuses None { get; } = new();

    /// <summary>The sets there are.</summary>
    public int Count => _sets.Count;

    /// <summary>
    /// Everything a character that wears <paramref name="worn"/> has for it, put together as
    /// the client does: the bonuses of its sets, then the abilities of each item. Clothes that
    /// have expired count until they are taken away, as in the client.
    /// </summary>
    public OptionList AbilitiesOf(WornEquipment worn)
    {
        ArgumentNullException.ThrowIfNull(worn);

        return new([.. Kinds.SelectMany(kind => GivenBy(kind.Category, kind.Pieces, worn)), .. worn.Options.Options]);
    }

    /// <summary>
    /// The configured sets: those of the file <see cref="ItemOptions.SetBonusesFile"/> names,
    /// found as <see cref="LocalFiles.Locate"/> finds a file from <paramref name="contentRoot"/>,
    /// in any <see cref="ClientDataFormat"/>, or <see cref="None"/> when it names none.
    /// </summary>
    /// <param name="items">The items' settings.</param>
    /// <param name="contentRoot">Where a relative file is looked for first.</param>
    /// <param name="table">The client's items, which say which clothes make a set.</param>
    /// <param name="found">Where the file was found, once it is.</param>
    /// <param name="problem">Why the named file cannot be used, for the message the server refuses to start with.</param>
    /// <returns>The sets, or null when the named file cannot be used.</returns>
    public static SetBonuses? LoadConfigured(IConfigurationSection items, string contentRoot, ItemTable table, out string? found, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(table);
        const string Setting = $"{ItemOptions.Section}:{nameof(ItemOptions.SetBonusesFile)}";

        found = null;
        problem = null;
        var file = items[nameof(ItemOptions.SetBonusesFile)];
        if (string.IsNullOrEmpty(file))
        {
            return None;
        }

        if (table.Count == 0)
        {
            problem = $"{Setting} needs {ItemOptions.Section}:{nameof(ItemOptions.DefinitionsFile)} too: without the client's items "
                + "the server cannot tell which clothes make a set";
            return null;
        }

        found = LocalFiles.Locate(file, contentRoot);
        if (found is null)
        {
            problem = $"{Setting} names {file}, which is not in {contentRoot} or any folder above it";
            return null;
        }

        IReadOnlyList<OptionSetDefinition> sets = [];
        var refusal = ClientDataFile.TryRead(found, out var bytes) ?? OptionTable.TryReadDefinitions(bytes, out sets);
        SetBonuses? bonuses = null;
        if (refusal is null)
        {
            try
            {
                bonuses = new SetBonuses(sets, table);
            }
            catch (ArgumentException exception)
            {
                refusal = exception.Message;
            }
        }

        problem = refusal is null ? null : $"The set bonuses in {found} cannot be used: {refusal}";
        return bonuses;
    }

    // Accessories, a partner and what is worn on the back are of no set, whatever their category.
    private static bool IsClothing(ItemType type) => type is (>= ItemType.Skin and <= ItemType.Clothes) or ItemType.Costume;

    private IEnumerable<ItemOption> GivenBy(ItemCategory category, int[] pieces, WornEquipment worn)
    {
        if (!_sets.TryGetValue(category, out var bonuses))
        {
            return [];
        }

        var count = worn.Items.Count(item => _items.Find(item.ItemId) is { } known && known.Category == category && IsClothing(known.Type));
        return bonuses.Zip(pieces).Where(bonus => bonus.Second <= count).Select(bonus => bonus.First);
    }
}
