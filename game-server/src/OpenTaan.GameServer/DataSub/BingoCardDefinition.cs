using System.Text.Json.Serialization;

namespace OpenTaan.GameServer.DataSub;

/// <summary>What fills a cell of a bingo card, numbered as the client's bingo card table numbers it.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<BingoCellKind>))]
public enum BingoCellKind
{
    /// <summary>A bingo material, such as a gem.</summary>
    Material = 0,

    /// <summary>Nothing: it is full from the start.</summary>
    Free = 1,

    /// <summary>An item of the items page, such as a ring, which the player picks.</summary>
    Ring = 2,
}

/// <summary>What a reward of a bingo card gives, numbered as the client's bingo card table numbers it.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<BingoRewardKind>))]
public enum BingoRewardKind
{
    /// <summary>An item.</summary>
    Item = 1,

    /// <summary>Gold.</summary>
    Gold = 2,

    /// <summary>Experience.</summary>
    Experience = 3,
}

/// <summary>One card of the client's bingo card table, as this server uses it.</summary>
/// <remarks>
/// What this server uses of a card, and what the table's JSON holds of it. See
/// <see cref="BingoCardTable.TryGetDefinitions"/>.
/// </remarks>
/// <param name="CardId">The id a shop row and the client name the card by, which the client's table files it under.</param>
/// <param name="GridSize">How many cells wide and high it is.</param>
/// <param name="RequiredLines">How many full lines, across, down or corner to corner, complete it.</param>
/// <param name="Cells">Its cells.</param>
/// <param name="Rewards">What completing it can give: one of them, drawn by weight.</param>
public sealed record BingoCardDefinition(
    uint CardId,
    byte GridSize,
    byte RequiredLines,
    IReadOnlyList<BingoCellDefinition> Cells,
    IReadOnlyList<BingoRewardDefinition> Rewards);

/// <summary>One cell of a bingo card.</summary>
/// <param name="Position">Where it is on the card, row by row, from 0.</param>
/// <param name="Kind">What fills it.</param>
/// <param name="ObjectiveId">The id the client's table gives what the cell asks for.</param>
/// <param name="MaterialItemId">The item that fills it, or 0 for a free cell.</param>
/// <param name="Required">How many of the item fill it, or 0 for a free cell.</param>
public sealed record BingoCellDefinition(byte Position, BingoCellKind Kind, uint ObjectiveId, uint MaterialItemId, byte Required);

/// <summary>One reward a bingo card can give.</summary>
/// <param name="Kind">What it gives.</param>
/// <param name="ItemIdOrAmount">The item it gives, or how much gold or experience.</param>
/// <param name="Weight">How likely it is, against the card's other rewards. The weights of a card need not add up to 100.</param>
/// <param name="Quantity">How many of the item it gives.</param>
/// <param name="Variant1">The item's first variant.</param>
/// <param name="Variant2">The item's second variant.</param>
/// <param name="Variant3">The item's third variant.</param>
/// <param name="Days">The days the item lasts, or null when the table gives it none.</param>
/// <param name="Expires">The time the item expires at whenever it is won, as the client shows it, or null when the table gives it none.</param>
public sealed record BingoRewardDefinition(
    BingoRewardKind Kind,
    uint ItemIdOrAmount,
    uint Weight,
    uint Quantity,
    uint Variant1,
    uint Variant2,
    uint Variant3,
    ushort? Days = null,
    DateTime? Expires = null);
