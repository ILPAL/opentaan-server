using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenTaan.GameServer.Shop;

/// <summary>Where the server finds what its shop sells.</summary>
public sealed class ShopOptions
{
    public const string Section = "Shop";

    /// <summary>
    /// The JSON file of the shop's rows, kept beside the server: the rows of the client's
    /// own shop, which a request names but does not describe. A relative path is looked for
    /// from the server's folder up. Unset, the shop sells nothing. See <see cref="ShopCatalog"/>.
    /// </summary>
    public string? CatalogFile { get; set; }
}

/// <summary>What a row of the shop is paid in.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ShopCurrency>))]
public enum ShopCurrency
{
    /// <summary>The character's gold.</summary>
    Gold,

    /// <summary>The account's cash.</summary>
    Cash,

    /// <summary>The character's league money.</summary>
    LeagueMoney,
}

/// <summary>One item a row of the shop sells.</summary>
/// <param name="ItemId">What it is; never 0.</param>
/// <param name="Quantity">How many; at least 1.</param>
/// <param name="Days">The days it lasts from when it is bought, at least 1, or null if it never expires.</param>
public sealed record ShopRowItem(uint ItemId, ushort Quantity, ushort? Days = null);

/// <summary>One row of the shop: what it sells, for how much, in which currency.</summary>
/// <param name="ShopItemId">The id the client names the row by; never 0.</param>
/// <param name="Currency">What it is paid in.</param>
/// <param name="Price">What it costs.</param>
/// <param name="Items">What it sells: one item or two, as the client's rows do.</param>
public sealed record ShopRow(uint ShopItemId, ShopCurrency Currency, uint Price, IReadOnlyList<ShopRowItem> Items);

/// <summary>The rows the shop sells, as the client has them in its own game data.</summary>
/// <remarks>
/// A request to buy names a row and the price the client shows for it, never what the
/// row sells, so the server must have the same rows. They come from a file whoever runs
/// the server keeps beside it, named by <see cref="ShopOptions.CatalogFile"/>; without one
/// the shop is closed and sells nothing.
/// </remarks>
public sealed class ShopCatalog
{
    // The client fills two items in a row, the second of them optional.
    private const int MostItems = 2;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    private readonly Dictionary<uint, ShopRow> _rows;

    /// <summary>A shop selling <paramref name="rows"/>.</summary>
    /// <exception cref="ArgumentException">There are no rows, two share an id, or one sells nothing a character could be given.</exception>
    public ShopCatalog(IReadOnlyList<ShopRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (rows.Count == 0)
        {
            throw new ArgumentException("A shop must sell at least one row.", nameof(rows));
        }

        _rows = [];
        foreach (var row in rows)
        {
            if (Problem(row) is { } problem)
            {
                throw new ArgumentException($"Row {row.ShopItemId} cannot be sold: {problem}.", nameof(rows));
            }

            if (!_rows.TryAdd(row.ShopItemId, row))
            {
                throw new ArgumentException($"Two rows have the id {row.ShopItemId}.", nameof(rows));
            }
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

    /// <summary>The row with <paramref name="shopItemId"/>, or null when the shop sells none.</summary>
    public ShopRow? Find(uint shopItemId) => _rows.GetValueOrDefault(shopItemId);

    /// <summary>
    /// The configured shop: the rows of the file <paramref name="shop"/> names, found as
    /// <see cref="LocalFiles.Locate"/> finds a file from <paramref name="contentRoot"/>, or
    /// <see cref="Closed"/> when it names none.
    /// </summary>
    /// <param name="shop">The shop's settings.</param>
    /// <param name="contentRoot">Where a relative file is looked for first.</param>
    /// <param name="found">Where the file was found, once it is.</param>
    /// <param name="problem">Why the named file cannot be used, for the message the server refuses to start with.</param>
    /// <returns>The shop, or null when the named file cannot be used.</returns>
    public static ShopCatalog? LoadConfigured(IConfigurationSection shop, string contentRoot, out string? found, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(shop);
        const string Setting = $"{ShopOptions.Section}:{nameof(ShopOptions.CatalogFile)}";

        found = null;
        problem = null;
        var file = shop[nameof(ShopOptions.CatalogFile)];
        if (string.IsNullOrEmpty(file))
        {
            return Closed;
        }

        found = LocalFiles.Locate(file, contentRoot);
        if (found is null)
        {
            problem = $"{Setting} names {file}, which is not in {contentRoot} or any folder above it";
            return null;
        }

        try
        {
            var table = JsonSerializer.Deserialize<ShopTable>(File.ReadAllBytes(found), Json)
                ?? throw new JsonException("The file holds null.");
            return new ShopCatalog(table.Rows);
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            problem = $"The shop's rows in {found} cannot be used: {exception.Message}";
            return null;
        }
    }

    private static string? Problem(ShopRow row) => row switch
    {
        { ShopItemId: 0 } => "the client names no row 0",
        { Items.Count: 0 or > MostItems } => $"a row sells one item or {MostItems}",
        _ when row.Items.Any(item => item.ItemId == 0) => "it sells item 0, which is no item",
        _ when row.Items.Any(item => item.Quantity == 0) => "it sells none of an item",
        _ when row.Items.Any(item => item.Days == 0) => "an item that expires lasts at least a day",
        _ when !Enum.IsDefined(row.Currency) => "it is paid in no currency the client has",
        _ => null,
    };

    // The file: the rows under "rows".
    private sealed record ShopTable(IReadOnlyList<ShopRow> Rows);
}
