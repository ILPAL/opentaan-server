namespace OpenTaan.GameServer.DataSub;

/// <summary>A set of the client's item option table, as this server uses it: what wearing clothes of one category gives.</summary>
/// <remarks>
/// What this server uses of the table, and what the table's JSON holds of it. See
/// <see cref="OptionTable.ToDefinitions"/>.
/// </remarks>
/// <param name="Category">The category of the clothes that make the set.</param>
/// <param name="Bonuses">What it gives, in the order a character that wears more and more of it comes to have them.</param>
public sealed record OptionSetDefinition(ItemCategory Category, IReadOnlyList<OptionSetBonus> Bonuses)
{
    /// <summary>Why neither the server nor its JSON can hold the set's values, or null when both can.</summary>
    internal string? ValueProblem => Bonuses.Any(bonus => !float.IsFinite(bonus.Value))
        ? $"a bonus of the set of category {(byte)Category} has a value that is not a number"
        : null;
}

/// <summary>One bonus of a set.</summary>
/// <param name="Type">What it changes, as the client numbers it.</param>
/// <param name="Value">By how much; for one that takes something away, such as damage to its own team, a negative number.</param>
public sealed record OptionSetBonus(byte Type, float Value);
