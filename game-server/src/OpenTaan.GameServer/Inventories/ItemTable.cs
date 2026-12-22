using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenTaan.GameServer.Inventories;

/// <summary>Where the server finds what each item of the client is.</summary>
public sealed class ItemOptions
{
    public const string Section = "Items";

    /// <summary>
    /// The JSON file of the client's items, kept beside the server: what kind of item each
    /// item id is, as the client's own game data says. A relative path is looked for from
    /// the server's folder up. Unset, the server knows no item, and refuses every item a
    /// player uses. See <see cref="ItemTable"/>.
    /// </summary>
    public string? DefinitionsFile { get; set; }
}

/// <summary>
/// What kind of item an item is, as the client's game data numbers it. The client decides
/// by it what an item does, such as which part of the appearance it is worn as, or what
/// using it does.
/// </summary>
/// <remarks>Only the kinds the server acts on are named; the rest stay numbers.</remarks>
public enum ItemType : ushort
{
    /// <summary>
    /// A material that fills the cells of a bingo card, kept in the bingo inventory. This
    /// server keeps no bingo cards yet, so its shop sells no row that gives one.
    /// </summary>
    BingoMaterial = 28,

    /// <summary>Renames its owner's character: the client asks for the new name when the player uses it.</summary>
    Rename = 40,
}

/// <summary>One item of the client's game data.</summary>
/// <param name="ItemId">The item's id; never 0.</param>
/// <param name="Type">What kind of item it is.</param>
public sealed record ItemDefinition(uint ItemId, ItemType Type);

/// <summary>The client's items, as its own game data has them.</summary>
/// <remarks>
/// A request names an item by its id only: what the item does is in the client's game
/// data, so the server must have the same table. It comes from a file whoever runs the
/// server keeps beside it, named by <see cref="ItemOptions.DefinitionsFile"/>; without one
/// the server knows no item.
/// </remarks>
public sealed class ItemTable
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    private readonly Dictionary<uint, ItemDefinition> _items;

    /// <summary>A table of <paramref name="items"/>.</summary>
    /// <exception cref="ArgumentException">There are no items, two share an id, or one has the id 0.</exception>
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

    /// <summary>The item with <paramref name="itemId"/>, or null when the table has none.</summary>
    public ItemDefinition? Find(uint itemId) => _items.GetValueOrDefault(itemId);

    /// <summary>
    /// The configured table: the items of the file <paramref name="items"/> names, found as
    /// <see cref="LocalFiles.Locate"/> finds a file from <paramref name="contentRoot"/>, or
    /// <see cref="None"/> when it names none.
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

        try
        {
            var table = JsonSerializer.Deserialize<ItemFile>(File.ReadAllBytes(found), Json)
                ?? throw new JsonException("The file holds null.");
            return new ItemTable(table.Items);
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            problem = $"The client's items in {found} cannot be used: {exception.Message}";
            return null;
        }
    }

    // The file: the items under "items".
    private sealed record ItemFile(IReadOnlyList<ItemDefinition> Items);
}
