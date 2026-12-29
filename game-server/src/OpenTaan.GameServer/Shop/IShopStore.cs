using OpenTaan.GameServer.Bingo;
using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Inventories;

namespace OpenTaan.GameServer.Shop;

/// <summary>Sells a character the rows of the shop: charges each, gives its items and its bingo card, and keeps a record of it.</summary>
public interface IShopStore
{
    /// <summary>
    /// Sells <paramref name="row"/> to a character, all of it or none: charges its price in
    /// its currency, from the character's gold or league money or its account's cash, gives
    /// it <paramref name="grants"/>, the row's bingo card, if it sells one, and the row's gold,
    /// if it gives any, up to the most a character can hold, and records the purchase. A character below the row's lowest level is refused, and so is a card past
    /// the <see cref="BingoRules.MostCards"/> a character can have.
    /// </summary>
    /// <param name="characterId">The character.</param>
    /// <param name="row">The row, whose price and currency are charged and whose bingo card and gold are given.</param>
    /// <param name="grants">The row's items, each where it is to go, in the row's order.</param>
    /// <param name="cardReward">What the row's bingo card gives once complete, or null when the row sells none.</param>
    /// <param name="now">When it is bought, from which the items' days are counted.</param>
    /// <param name="cancellationToken">Stops waiting.</param>
    /// <exception cref="ArgumentException">The row sells a bingo card and there is no reward for it, or the reverse.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A grant is of no item, of none of it, or one no inventory can hold.</exception>
    ValueTask<PurchaseResult> BuyAsync(uint characterId, ShopRow row, IReadOnlyList<ItemGrant> grants, BingoRewardDefinition? cardReward,
        DateTimeOffset now, CancellationToken cancellationToken);
}

/// <summary>What became of a purchase.</summary>
public enum PurchaseOutcome : byte
{
    /// <summary>Paid for, and the character has every item and the card.</summary>
    Bought,

    /// <summary>The balance it is paid from is below its price; nothing changed.</summary>
    NotEnoughMoney,

    /// <summary>The items did not all fit; nothing changed.</summary>
    InventoryFull,

    /// <summary>The character is below the row's lowest level; nothing changed.</summary>
    LevelTooLow,

    /// <summary>The character has as many bingo cards as it can; nothing changed.</summary>
    BingoCardsFull,

    /// <summary>There is no such character.</summary>
    NoSuchCharacter,
}

/// <summary>What became of a purchase and, once bought, what the character has after it.</summary>
/// <param name="Outcome">What became of it.</param>
/// <param name="Balance">What is left of the balance it was paid from; 0 unless bought.</param>
/// <param name="Items">Every item the character owns after it, as <see cref="IInventoryStore.ReadItemsAsync"/> orders them; none unless bought.</param>
/// <param name="Changed">The inventories it changed, whose contents the client is to be sent again; none unless bought.</param>
/// <param name="Card">The bingo card bought, or null when the row sells none.</param>
/// <param name="GoldAfterGift">The character's gold with what the row gave, or null when it gives none.</param>
public sealed record PurchaseResult(PurchaseOutcome Outcome, uint Balance, IReadOnlyList<StoredItem> Items, IReadOnlySet<InventoryKind> Changed,
    StoredBingoCard? Card = null, uint? GoldAfterGift = null)
{
    /// <summary>A purchase that changed nothing, for <paramref name="outcome"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="outcome"/> is <see cref="PurchaseOutcome.Bought"/>.</exception>
    public static PurchaseResult Refused(PurchaseOutcome outcome) =>
        outcome == PurchaseOutcome.Bought
            ? throw new ArgumentOutOfRangeException(nameof(outcome), outcome, "A refusal gives a reason.")
            : new(outcome, 0, [], new HashSet<InventoryKind>());
}
