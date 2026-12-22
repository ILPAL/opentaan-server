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
/// <param name="Items">What it sells: one item or two, as the client's rows do.</param>
public sealed record ShopRow(uint ShopItemId, ShopCurrency Currency, uint Price, IReadOnlyList<ShopRowItem> Items);
