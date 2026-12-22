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
    /// A material that fills the cells of a bingo card, kept in the bingo inventory. This
    /// server keeps no bingo cards yet, so its shop sells no row that gives one.
    /// </summary>
    BingoMaterial = 28,

    /// <summary>Renames its owner's character: the client asks for the new name when the player uses it.</summary>
    Rename = 40,
}

/// <summary>One item of the client's game data, as this server uses it.</summary>
/// <remarks>
/// What this server uses of an item of the client's item table, and what the table's JSON
/// holds of it. See <see cref="ItemDefTable.ToDefinitions"/>.
/// </remarks>
/// <param name="ItemId">The id a request names the item by, which the client's item table files it under; never 0.</param>
/// <param name="Type">What kind of item it is.</param>
public sealed record ItemDefinition(uint ItemId, ItemType Type);
