using OpenTaan.GameServer.DataSub;

namespace OpenTaan.GameServer.Inventories;

/// <summary>Where the server finds what each item of the client is.</summary>
public sealed class ItemOptions
{
    public const string Section = "Items";

    /// <summary>
    /// A local copy of the client's item table, kept beside the server, in any
    /// <see cref="ClientDataFormat"/>: what kind of item each item id is, as the client's own
    /// game data says. A relative path is looked for from the server's folder up. Unset, the
    /// server knows no item, and refuses every item a player uses. See <see cref="ItemTable"/>.
    /// </summary>
    public string? DefinitionsFile { get; set; }

    /// <summary>
    /// A local copy of the client's item option table, kept beside the server, in any
    /// <see cref="ClientDataFormat"/>: what wearing a set of clothes gives. A relative path is
    /// looked for from the server's folder up. Unset, the server gives no set bonuses, and a
    /// set gives only what its wearer's client adds by itself; set, it needs
    /// <see cref="DefinitionsFile"/> too, to tell which clothes make a set. See
    /// <see cref="SetBonuses"/>.
    /// </summary>
    public string? SetBonusesFile { get; set; }
}

/// <summary>The client's items, as its own game data has them.</summary>
/// <remarks>
/// A request names an item by its id only: what the item does is in the client's game
/// data, so the server must have the same table. It comes from a file whoever runs the
/// server keeps beside it, named by <see cref="ItemOptions.DefinitionsFile"/>; without one
/// the server knows no item.
/// </remarks>
public sealed class ItemTable
{
    private readonly Dictionary<uint, ItemDefinition> _items;

    /// <summary>A table of <paramref name="items"/>.</summary>
    /// <exception cref="ArgumentException">There are no items, two share an id, one has the id 0, or an ability's value is not a number.</exception>
    public ItemTable(IReadOnlyList<ItemDefinition> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (items.Count == 0)
        {
            throw new ArgumentException("A table of items must hold at least one.", nameof(items));
        }

        _items = [];
        foreach (var item in items)
        {
            if (item.ItemId == 0)
            {
                throw new ArgumentException("No item has the id 0: the client names no item by it.", nameof(items));
            }

            if (item.AbilityProblem is { } problem)
            {
                throw new ArgumentException($"The table is refused: {problem}.", nameof(items));
            }

            if (!_items.TryAdd(item.ItemId, item))
            {
                throw new ArgumentException($"Two items have the id {item.ItemId}.", nameof(items));
            }
        }
    }

    private ItemTable()
    {
        _items = [];
    }

    /// <summary>The table of a server with no file of the client's items: it knows none.</summary>
    public static ItemTable None { get; } = new();

    /// <summary>The items it knows.</summary>
    public int Count => _items.Count;

    /// <summary>
    /// Whether the file says which category any item is of. JSON converted before this server
    /// used the categories says none, and then no clothes make a set.
    /// </summary>
    public bool KnowsCategories => _items.Values.Any(item => item.Category is not null);

    /// <summary>
    /// Whether the file says how many soul points each item gives that gives them. JSON
    /// converted before this server used the number does not, and then none of them can be used.
    /// </summary>
    public bool KnowsSoulPoints => _items.Values.All(item => item.Type != ItemType.SoulPoints || item.SoulPoints is not null);

    /// <summary>The item with <paramref name="itemId"/>, or null when the table has none.</summary>
    public ItemDefinition? Find(uint itemId) => _items.GetValueOrDefault(itemId);

    /// <summary>
    /// Whether the item with <paramref name="itemId"/> is made to be worn as
    /// <paramref name="part"/> of the appearance. A server that knows no items cannot tell, and
    /// takes the client's word: any item is. One that knows some says no of an item it does not know.
    /// </summary>
    public bool IsWornAs(uint itemId, byte part) => Count == 0 || Find(itemId)?.Part == part;

    /// <summary>
    /// The configured table: the items of the file <paramref name="items"/> names, found as
    /// <see cref="LocalFiles.Locate"/> finds a file from <paramref name="contentRoot"/>, in
    /// any <see cref="ClientDataFormat"/>, or <see cref="None"/> when it names none.
    /// </summary>
    /// <param name="items">The items' settings.</param>
    /// <param name="contentRoot">Where a relative file is looked for first.</param>
    /// <param name="found">Where the file was found, once it is.</param>
    /// <param name="problem">Why the named file cannot be used, for the message the server refuses to start with.</param>
    /// <returns>The table, or null when the named file cannot be used.</returns>
    public static ItemTable? LoadConfigured(IConfigurationSection items, string contentRoot, out string? found, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(items);
        const string Setting = $"{ItemOptions.Section}:{nameof(ItemOptions.DefinitionsFile)}";

        found = null;
        problem = null;
        var file = items[nameof(ItemOptions.DefinitionsFile)];
        if (string.IsNullOrEmpty(file))
        {
            return None;
        }

        found = LocalFiles.Locate(file, contentRoot);
        if (found is null)
        {
            problem = $"{Setting} names {file}, which is not in {contentRoot} or any folder above it";
            return null;
        }

        IReadOnlyList<ItemDefinition> definitions = [];
        var refusal = ClientDataFile.TryRead(found, out var bytes) ?? ItemDefTable.TryReadDefinitions(bytes, out definitions);
        ItemTable? table = null;
        if (refusal is null)
        {
            try
            {
                table = new ItemTable(definitions);
            }
            catch (ArgumentException exception)
            {
                refusal = exception.Message;
            }
        }

        problem = refusal is null ? null : $"The client's items in {found} cannot be used: {refusal}";
        return table;
    }
}
