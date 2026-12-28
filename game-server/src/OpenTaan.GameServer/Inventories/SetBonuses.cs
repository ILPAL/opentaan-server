using OpenTaan.GameServer.DataSub;
using OpenTaan.Protocol.Items;

namespace OpenTaan.GameServer.Inventories;

/// <summary>What wearing a set of clothes gives, as the client has it in its own game data.</summary>
/// <remarks>
/// A set is not one costume: any clothes of one <see cref="ItemCategory"/> make it, and more
/// of them give more of its bonuses. The bonuses come from a file whoever runs the server
/// keeps beside it, named by <see cref="ItemOptions.SetBonusesFile"/>; without one there are
/// none.
/// </remarks>
public sealed class SetBonuses
{
    private readonly Dictionary<ItemCategory, OptionList> _sets;

    /// <summary>The bonuses of <paramref name="sets"/>.</summary>
    /// <exception cref="ArgumentException">There are no sets, two are of one category, or a bonus's value is not a number.</exception>
    public SetBonuses(IReadOnlyList<OptionSetDefinition> sets)
    {
        ArgumentNullException.ThrowIfNull(sets);
        if (sets.Count == 0)
        {
            throw new ArgumentException("A table of set bonuses must hold at least one set.", nameof(sets));
        }

        _sets = [];
        foreach (var set in sets)
        {
            if (set.ValueProblem is { } problem)
            {
                throw new ArgumentException($"The table is refused: {problem}.", nameof(sets));
            }

            if (!_sets.TryAdd(set.Category, new OptionList([.. set.Bonuses.Select(bonus => new ItemOption(bonus.Type, bonus.Value))])))
            {
                throw new ArgumentException($"Two sets are of category {(byte)set.Category}.", nameof(sets));
            }
        }
    }

    private SetBonuses()
    {
        _sets = [];
    }

    /// <summary>The sets of a server with no file of them: there are none.</summary>
    public static SetBonuses None { get; } = new();

    /// <summary>The sets there are.</summary>
    public int Count => _sets.Count;

    /// <summary>
    /// Everything the set of <paramref name="category"/> gives, in the order a character that
    /// wears more and more of it comes to have it, or null when there is no such set.
    /// </summary>
    public OptionList? Find(ItemCategory category) => _sets.GetValueOrDefault(category);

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
                bonuses = new SetBonuses(sets);
            }
            catch (ArgumentException exception)
            {
                refusal = exception.Message;
            }
        }

        problem = refusal is null ? null : $"The set bonuses in {found} cannot be used: {refusal}";
        return bonuses;
    }
}
