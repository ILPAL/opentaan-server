using System.Text.Json.Serialization;

namespace OpenTaan.GameServer.DataSub;

/// <summary>What a row of the shop is paid in, numbered as the client's shop table numbers it.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ShopCurrency>))]
public enum ShopCurrency
{
    /// <summary>The character's gold.</summary>
    Gold = 0,

    /// <summary>The account's cash.</summary>
    Cash = 1,

    /// <summary>The character's league money.</summary>
    LeagueMoney = 2,
}

/// <summary>One item a row of the shop sells.</summary>
/// <param name="ItemId">What it is; never 0.</param>
/// <param name="Quantity">How many; at least 1.</param>
/// <param name="Days">The days it lasts from when it is bought, at least 1, or null if it never expires.</param>
public sealed record ShopRowItem(uint ItemId, ushort Quantity, ushort? Days = null);

/// <summary>One row of the shop: what it sells, for how much, in which currency.</summary>
/// <remarks>
/// What this server uses of a row of the client's shop table, and what the table's JSON
/// holds of it. See <see cref="ShopTable.TryGetListedRows"/>.
/// </remarks>
/// <param name="ShopItemId">The id the client names the row by; never 0.</param>
/// <param name="Currency">What it is paid in.</param>
/// <param name="Price">What it costs.</param>
/// <param name="Items">The items it sells: one or two, as the client's rows do, or none when it sells a bingo card.</param>
/// <param name="BingoCardId">The bingo card it sells, by its id in the client's bingo card table, or null for none.</param>
/// <param name="MinimumLevel">The lowest level a character may buy it at, or null when any may.</param>
/// <param name="GivenGold">The gold it gives the buyer besides, or null for none.</param>
public sealed record ShopRow(
    uint ShopItemId,
    ShopCurrency Currency,
    uint Price,
    IReadOnlyList<ShopRowItem> Items,
    uint? BingoCardId = null,
    ushort? MinimumLevel = null,
    uint? GivenGold = null);
