using System.Text.Json.Serialization;

namespace OpenTaan.GameServer.DataSub;

/// <summary>
/// What kind of item an item is, as the client's game data numbers it. The client decides
/// by it what an item does, such as which part of the appearance it is worn as, or what
/// using it does.
/// </summary>
/// <remarks>Only the kinds the server acts on are named; the rest stay numbers.</remarks>
public enum ItemType : ushort
{
    /// <summary>
    /// The skin, the first of the pieces of clothing. The kinds from it to
    /// <see cref="Clothes"/> are each worn as a part of their own, such as hair or a hat.
    /// </summary>
    Skin = 10,

    /// <summary>The clothes proper, the last of the pieces of clothing.</summary>
    Clothes = 18,

    /// <summary>A whole costume, worn over the pieces of clothing.</summary>
    Costume = 22,

    /// <summary>
    /// A material that fills the cells of a bingo card, such as a gem, kept in the bingo
    /// inventory, where a purchase from the shop puts it.
    /// </summary>
    BingoMaterial = 28,

    /// <summary>Renames its owner's character: the client asks for the new name when the player uses it.</summary>
    Rename = 40,

    /// <summary>Gives its owner's character soul points when the player uses it: <see cref="ItemDefinition.SoulPoints"/> of them.</summary>
    SoulPoints = 41,
}

/// <summary>Whether a character wears an item, and as what, as the client's game data numbers it.</summary>
/// <remarks>
/// Only the categories whose clothes make a set are named; the rest stay numbers. The client
/// files what a set gives under the number of its category.
/// </remarks>
public enum ItemCategory : byte
{
    /// <summary>Ordinary clothes.</summary>
    Normal = 1,

    /// <summary>Premium clothes, whose set gives more.</summary>
    Premium = 2,
}

/// <summary>One item of the client's game data, as this server uses it.</summary>
/// <remarks>
/// What this server uses of an item of the client's item table, and what the table's JSON
/// holds of it. See <see cref="ItemDefTable.ToDefinitions"/>.
/// </remarks>
/// <param name="ItemId">The id a request names the item by, which the client's item table files it under; never 0.</param>
/// <param name="Type">What kind of item it is.</param>
/// <param name="OptionGroups">
/// The groups the item's abilities are drawn from, in order, some of them empty; null for an
/// item with no abilities. In the client's table a ring has them, and a bracelet and a
/// necklace, whose groups each hold a single ability of a single value.
/// </param>
/// <param name="Category">
/// Whether a character wears it, and as what; null when the file does not say, as in JSON
/// converted before this server used it.
/// </param>
/// <param name="SoulPoints">
/// How many soul points using it gives, for an item of the kind <see cref="ItemType.SoulPoints"/>;
/// null for any other, and when the file does not say, as in JSON converted before this
/// server used it.
/// </param>
public sealed record ItemDefinition(
    uint ItemId,
    ItemType Type,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<IReadOnlyList<OptionRange>>? OptionGroups = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    ItemCategory? Category = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    uint? SoulPoints = null)
{
    /// <summary>Why neither the server nor its JSON can hold the item's abilities, or null when both can.</summary>
    internal string? AbilityProblem =>
        OptionGroups?.SelectMany(group => group).Any(range => !float.IsFinite(range.From) || !float.IsFinite(range.To)) == true
            ? $"an ability of the item {ItemId} has a value that is not a number"
            : null;

    /// <summary>The part of the appearance it is worn as, or null for an item that is not worn: which kind is which part is in the client's code.</summary>
    internal byte? Part => (ushort)Type switch
    {
        >= 10 and <= 18 and var type => (byte)(type - 10),
        >= 20 and <= 26 and var type => (byte)(type - 11),
        _ => null,
    };
}

/// <summary>An ability an item can be given, and the values it can have.</summary>
/// <param name="Type">What it changes, as the client numbers it.</param>
/// <param name="From">The value at its weakest; for an ability that takes something away, such as a delay, a negative one.</param>
/// <param name="To">The value at its strongest.</param>
public sealed record OptionRange(byte Type, float From, float To);
