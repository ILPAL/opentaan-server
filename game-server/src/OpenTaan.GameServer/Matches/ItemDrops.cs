using OpenTaan.GameServer.DataSub;

namespace OpenTaan.GameServer.Matches;

/// <summary>The items a box or a bonus gives in a match between teams, and the server's draw of one.</summary>
/// <remarks>
/// The server draws uniformly from <see cref="MatchOptions.ItemBoxItemIds"/> or from the
/// IDs in a drop table named by <see cref="MatchOptions.ItemDropsFile"/>. The client uses
/// its own drop table, where each item's weight depends on the turn's drop quality.
/// </remarks>
public sealed class ItemDrops
{
    /// <summary>The item the client gives for "no item", which no row may name.</summary>
    public const ushort NoItem = 0;

    /// <summary>The items of <paramref name="rows"/>, each once, in the order the rows have them.</summary>
    /// <exception cref="ArgumentException">There are no rows, or a row names no item.</exception>
    public ItemDrops(IReadOnlyList<ItemDropRow> rows)
        : this((rows ?? throw new ArgumentNullException(nameof(rows))).Select(row => row.ItemId), nameof(rows))
    {
    }

    private ItemDrops(IEnumerable<ushort> itemIds, string parameterName)
    {
        Items = [.. itemIds.Distinct()];
        if (Items.Count == 0)
        {
            throw new ArgumentException("An item drop pool must contain at least one item ID.", parameterName);
        }

        if (Items.Contains(NoItem))
        {
            throw new ArgumentException($"The client uses item ID {NoItem} for no item.", parameterName);
        }
    }

    /// <summary>The items a box or a bonus can give, each once.</summary>
    public IReadOnlyList<ushort> Items { get; }

    /// <summary>Whether a box or a bonus can give <paramref name="itemId"/>.</summary>
    public bool Gives(ushort itemId) => Items.Contains(itemId);

    /// <summary>Draws the item a box or a bonus gives: any of <see cref="Items"/>, each as likely as another.</summary>
    public ushort Draw(Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return Items[random.Next(Items.Count)];
    }

    /// <summary>Loads the configured item pool. A named drop table overrides the inline IDs.</summary>
    public static ItemDrops? LoadConfigured(IConfigurationSection matches, string contentRoot, out string? found, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(matches);
        var file = matches[nameof(MatchOptions.ItemDropsFile)];
        if (!string.IsNullOrEmpty(file))
        {
            return Load(file, contentRoot, out found, out problem);
        }

        var pool = matches.GetSection(nameof(MatchOptions.ItemBoxItemIds));
        found = null;
        try
        {
            var itemIds = pool.Get<ushort[]>(binder => binder.ErrorOnUnknownConfiguration = true) ?? [];
            var drops = new ItemDrops(itemIds, nameof(MatchOptions.ItemBoxItemIds));
            problem = null;
            return drops;
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
        {
            problem = $"{pool.Path} cannot be used: {exception.Message}";
            return null;
        }
    }

    /// <summary>
    /// Reads the drop table from <paramref name="file"/>, found as <see cref="LocalFiles.Locate"/>
    /// finds a file from <paramref name="contentRoot"/>, in any <see cref="ClientDataFormat"/>:
    /// the client's own file, its XML, or the JSON of its rows.
    /// </summary>
    /// <param name="file">The file the setting names, or null when it names none.</param>
    /// <param name="contentRoot">Where a relative <paramref name="file"/> is looked for first.</param>
    /// <param name="found">Where the file was found, once it is.</param>
    /// <param name="problem">Why there is no table, for the message the server refuses to start with.</param>
    /// <returns>The table, or null when it cannot be had.</returns>
    public static ItemDrops? Load(string? file, string contentRoot, out string? found, out string? problem)
    {
        const string Setting = $"{MatchOptions.Section}:{nameof(MatchOptions.ItemDropsFile)}";
        found = null;
        if (string.IsNullOrEmpty(file))
        {
            problem = $"{Setting} must name the client's item drop table, which boxes and bonuses give their items from";
            return null;
        }

        found = LocalFiles.Locate(file, contentRoot);
        if (found is null)
        {
            problem = $"{Setting} names {file}, which is not in {contentRoot} or any folder above it";
            return null;
        }

        IReadOnlyList<ItemDropRow> rows = [];
        var refusal = ClientDataFile.TryRead(found, out var bytes) ?? ItemDropTable.TryReadDrops(bytes, out rows);
        ItemDrops? drops = null;
        if (refusal is null)
        {
            try
            {
                drops = new ItemDrops(rows);
            }
            catch (ArgumentException exception)
            {
                refusal = exception.Message;
            }
        }

        problem = refusal is null ? null : $"The item drop table in {found} cannot be used: {refusal}";
        return drops;
    }
}
