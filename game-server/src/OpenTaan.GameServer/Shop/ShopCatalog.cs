using OpenTaan.GameServer.Bingo;
using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Inventories;

namespace OpenTaan.GameServer.Shop;

/// <summary>Where the server finds what its shop sells.</summary>
public sealed class ShopOptions
{
    public const string Section = "Shop";

    /// <summary>
    /// The client's shop table, kept beside the server: its own file, its XML or the JSON of
    /// its rows, told apart by their content. The rows are the client's own, which a request
    /// names but does not describe. A relative path is looked for from the server's folder
    /// up. Unset, the shop sells nothing; set, it needs <see cref="ItemOptions.DefinitionsFile"/>
    /// too, to tell the bingo materials its rows give. See <see cref="ShopCatalog"/>.
    /// </summary>
    public string? CatalogFile { get; set; }
}

/// <summary>The rows the shop sells, as the client has them in its own game data.</summary>
/// <remarks>
/// <para>
/// A request to buy names a row and the price the client shows for it, never what the
/// row sells, so the server must have the same rows. They come from a file whoever runs
/// the server keeps beside it, named by <see cref="ShopOptions.CatalogFile"/>; without one
/// the shop is closed and sells nothing.
/// </para>
/// <para>
/// A bingo material goes in the bingo inventory, as most rows paid in cash give gems with
/// their item. The client never looks for expired items there, so a row that gives one that
/// expires is refused. Which items are bingo materials comes from the client's items, so a
/// configured shop needs them too.
/// </para>
/// <para>
/// A row may sell a bingo card, which it names and does not describe. With no bingo cards,
/// those rows are left out and the shop sells the rest; with some, a row that sells one that
/// is not among them is refused.
/// </para>
/// </remarks>
public sealed class ShopCatalog
{
    // The client fills two items in a row, the second of them optional.
    private const int MostItems = 2;

    private readonly Dictionary<uint, ShopRow> _rows;

    /// <summary>A shop selling <paramref name="rows"/>, knowing no item and no bingo card.</summary>
    /// <exception cref="ArgumentException">There are no rows, two share an id, or one sells nothing a character could be given.</exception>
    public ShopCatalog(IReadOnlyList<ShopRow> rows)
        : this(rows, ItemTable.None, BingoCatalog.None)
    {
    }

    /// <summary>A shop selling <paramref name="rows"/>, whose bingo materials <paramref name="items"/> say which are, and whose bingo cards are among <paramref name="cards"/>.</summary>
    /// <exception cref="ArgumentException">There are no rows, two share an id, or one sells nothing a character could be given.</exception>
    public ShopCatalog(IReadOnlyList<ShopRow> rows, ItemTable items, BingoCatalog cards)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(cards);
        if (rows.Count == 0)
        {
            throw new ArgumentException("A shop must sell at least one row.", nameof(rows));
        }

        _rows = [];
        var ids = new HashSet<uint>();
        foreach (var row in rows)
        {
            if ((Problem(row) ?? ExpiringMaterial(row, items) ?? UnknownCard(row, cards)) is { } problem)
            {
                throw new ArgumentException($"Row {row.ShopItemId} cannot be sold: {problem}.", nameof(rows));
            }

            if (!ids.Add(row.ShopItemId))
            {
                throw new ArgumentException($"Two rows have the id {row.ShopItemId}.", nameof(rows));
            }

            if (row.BingoCardId is not null && cards.Count == 0)
            {
                BingoRowsLeftOut++;
                continue;
            }

            _rows.Add(row.ShopItemId, row);
        }
    }

    private ShopCatalog()
    {
        _rows = [];
    }

    /// <summary>The shop of a server with no rows to sell: it sells nothing.</summary>
    public static ShopCatalog Closed { get; } = new();

    /// <summary>The rows it sells.</summary>
    public int Count => _rows.Count;

    /// <summary>How many rows it does not sell because they sell a bingo card and there are none.</summary>
    public int BingoRowsLeftOut { get; }

    /// <summary>The row with <paramref name="shopItemId"/>, or null when the shop sells none.</summary>
    public ShopRow? Find(uint shopItemId) => _rows.GetValueOrDefault(shopItemId);

    /// <summary>
    /// The configured shop: the rows of the file <paramref name="shop"/> names, found as
    /// <see cref="LocalFiles.Locate"/> finds a file from <paramref name="contentRoot"/>, in
    /// any <see cref="ClientDataFormat"/>, or <see cref="Closed"/> when it names none.
    /// </summary>
    /// <param name="shop">The shop's settings.</param>
    /// <param name="contentRoot">Where a relative file is looked for first.</param>
    /// <param name="items">The client's items, which say which items are bingo materials.</param>
    /// <param name="cards">The bingo cards there are.</param>
    /// <param name="found">Where the file was found, once it is.</param>
    /// <param name="problem">Why the named file cannot be used, for the message the server refuses to start with.</param>
    /// <returns>The shop, or null when the named file cannot be used.</returns>
    public static ShopCatalog? LoadConfigured(IConfigurationSection shop, string contentRoot, ItemTable items, BingoCatalog cards, out string? found, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(shop);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(cards);
        const string Setting = $"{ShopOptions.Section}:{nameof(ShopOptions.CatalogFile)}";

        found = null;
        problem = null;
        var file = shop[nameof(ShopOptions.CatalogFile)];
        if (string.IsNullOrEmpty(file))
        {
            return Closed;
        }

        if (items.Count == 0)
        {
            problem = $"{Setting} needs {ItemOptions.Section}:{nameof(ItemOptions.DefinitionsFile)} too: without the client's items "
                + "the server cannot tell which items the shop's rows give are bingo materials, which go in the bingo inventory";
            return null;
        }

        found = LocalFiles.Locate(file, contentRoot);
        if (found is null)
        {
            problem = $"{Setting} names {file}, which is not in {contentRoot} or any folder above it";
            return null;
        }

        IReadOnlyList<ShopRow> rows = [];
        var refusal = ClientDataFile.TryRead(found, out var bytes) ?? ShopTable.TryReadRows(bytes, out rows);
        ShopCatalog? catalog = null;
        if (refusal is null)
        {
            try
            {
                catalog = new ShopCatalog(rows, items, cards);
            }
            catch (ArgumentException exception)
            {
                refusal = exception.Message;
            }
        }

        problem = refusal is null ? null : $"The shop's rows in {found} cannot be used: {refusal}";
        return catalog;
    }

    // A bingo material goes in the bingo inventory, where the client never looks for expired items.
    private static string? ExpiringMaterial(ShopRow row, ItemTable items) =>
        row.Items.Any(item => item.Days is not null && items.Find(item.ItemId)?.Type == ItemType.BingoMaterial)
            ? "it gives a bingo material that expires, and the client never looks for expired items in the bingo inventory"
            : null;

    private static string? UnknownCard(ShopRow row, BingoCatalog cards) =>
        row.BingoCardId is { } cardId && cards.Count > 0 && cards.Find(cardId) is null
            ? $"it sells bingo card {cardId}, which is not among the bingo cards"
            : null;

    private static string? Problem(ShopRow row) => row switch
    {
        { ShopItemId: 0 } => "the client names no row 0",
        { BingoCardId: 0 } => "the client names no bingo card 0",
        { Items.Count: 0, BingoCardId: null } or { Items.Count: > MostItems } => $"a row sells one item or {MostItems}, or a bingo card",
        _ when row.Items.Any(item => item.ItemId == 0) => "it sells item 0, which is no item",
        _ when row.Items.Any(item => item.Quantity == 0) => "it sells none of an item",
        _ when row.Items.Any(item => item.Days == 0) => "an item that expires lasts at least a day",
        { GivenGold: 0 } => "a row that gives gold gives some",
        _ when !Enum.IsDefined(row.Currency) => "it is paid in no currency the client has",
        _ => null,
    };
}
