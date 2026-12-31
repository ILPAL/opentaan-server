using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Inventories;

namespace OpenTaan.GameServer.Bingo;

/// <summary>Keeps the bingo cards each character owns. A card is bought through <see cref="Shop.IShopStore"/>.</summary>
public interface IBingoStore
{
    /// <summary>The cards a character owns, the one bought first first; none for a character that does not exist.</summary>
    ValueTask<IReadOnlyList<StoredBingoCard>> ReadCardsAsync(uint characterId, CancellationToken cancellationToken);

    /// <summary>Takes a card from a character for good.</summary>
    /// <returns>Whether the character owned it.</returns>
    ValueTask<bool> DeleteCardAsync(uint characterId, uint cardId, CancellationToken cancellationToken);

    /// <summary>
    /// Fills a cell of one of a character's cards, all at once: takes as many of
    /// <paramref name="material"/> as the cell requires from one stack of the character's.
    /// </summary>
    /// <param name="characterId">The character.</param>
    /// <param name="cardId">The card.</param>
    /// <param name="cell">The cell, one of the card's own that is not free.</param>
    /// <param name="material">The stack, as its owner's client names it.</param>
    /// <param name="now">When it is filled, by which the material may not have expired.</param>
    /// <param name="cancellationToken">Stops waiting.</param>
    /// <returns>
    /// The card and the items after it, or null, and nothing changed, when the character does
    /// not own the card, the cell is full already, or it owns no such stack of enough of it.
    /// </returns>
    ValueTask<BingoFill?> FillCellAsync(uint characterId, uint cardId, BingoCellDefinition cell, BingoMaterial material,
        DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// Gives a character the reward of one of its cards, takes the card, and records the
    /// claim: all of it or none.
    /// </summary>
    /// <param name="characterId">The character.</param>
    /// <param name="cardId">The card.</param>
    /// <param name="definition">Which card it is, which says when it is complete.</param>
    /// <param name="grants">The reward's item, where it is to go, or nothing for one of gold or experience, which the card's own reward says.</param>
    /// <param name="now">When it is claimed.</param>
    /// <param name="cancellationToken">Stops waiting.</param>
    ValueTask<BingoClaim> ClaimAsync(uint characterId, uint cardId, BingoCardDefinition definition, IReadOnlyList<ItemGrant> grants,
        DateTimeOffset now, CancellationToken cancellationToken);
}

/// <summary>A bingo card a character owns.</summary>
/// <param name="CardId">Its id, which no other card of any character has.</param>
/// <param name="CardDefId">Which card of the client's bingo card table it is.</param>
/// <param name="Reward">What it gives once complete, drawn when it was bought.</param>
/// <param name="FilledCells">The positions, from 0 and in order, of the cells its owner filled; a free cell is never one.</param>
public sealed record StoredBingoCard(uint CardId, uint CardDefId, BingoRewardDefinition Reward, IReadOnlyList<byte> FilledCells)
{
    /// <summary>Whether <paramref name="other"/> is the same card with the same cells filled.</summary>
    public bool Equals(StoredBingoCard? other) =>
        other is not null && CardId == other.CardId && CardDefId == other.CardDefId && Reward == other.Reward
        && FilledCells.SequenceEqual(other.FilledCells);

    public override int GetHashCode() => HashCode.Combine(CardId, CardDefId, Reward, FilledCells.Count);
}

/// <summary>The stack a cell is filled from, as its owner's client names it.</summary>
/// <remarks>
/// For an item the player picks, such as a ring, the client sends only the low 32 bits of its
/// id. So an id with no others names an item by those alone.
/// </remarks>
/// <param name="ItemUid">The id the client names it by.</param>
/// <param name="Kind">The inventory the client shows it in.</param>
/// <param name="ItemId">What the client shows it is.</param>
public readonly record struct BingoMaterial(ulong ItemUid, InventoryKind Kind, uint ItemId)
{
    /// <summary>Whether <paramref name="item"/> is this one.</summary>
    public bool Is(StoredItem item) =>
        (item.ItemUid == ItemUid || (uint)item.ItemUid == ItemUid) && item.Place.Kind == Kind && item.Details.ItemId == ItemId;
}

/// <summary>A cell filled.</summary>
/// <param name="Card">The card, with the cell full.</param>
/// <param name="Items">Every item the character owns after it, as <see cref="IInventoryStore.ReadItemsAsync"/> orders them.</param>
/// <param name="Changed">The inventory the material came from, whose contents the client is to be sent again.</param>
public sealed record BingoFill(StoredBingoCard Card, IReadOnlyList<StoredItem> Items, IReadOnlySet<InventoryKind> Changed);

/// <summary>What became of a claim.</summary>
public enum BingoClaimOutcome : byte
{
    /// <summary>The character has the reward, and the card is gone.</summary>
    Claimed,

    /// <summary>The character owns no such card.</summary>
    NoSuchCard,

    /// <summary>The card is not complete; nothing changed.</summary>
    NotComplete,

    /// <summary>The reward's item did not fit; nothing changed.</summary>
    InventoryFull,
}

/// <summary>What became of a claim and, once claimed, what the reward changed.</summary>
/// <param name="Outcome">What became of it.</param>
/// <param name="Items">Every item the character owns after it, as <see cref="IInventoryStore.ReadItemsAsync"/> orders them; none unless claimed.</param>
/// <param name="Changed">The inventories the reward changed, whose contents the client is to be sent again; none unless claimed.</param>
/// <param name="Progress">The character's gold and experience after a reward of either, or null when it was an item or nothing was claimed.</param>
public sealed record BingoClaim(BingoClaimOutcome Outcome, IReadOnlyList<StoredItem> Items, IReadOnlySet<InventoryKind> Changed,
    CharacterProgress? Progress)
{
    /// <summary>The character's level before the reward; 0 unless claimed.</summary>
    public ushort LevelBefore { get; init; }

    /// <summary>A claim that changed nothing, for <paramref name="outcome"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="outcome"/> is <see cref="BingoClaimOutcome.Claimed"/>.</exception>
    public static BingoClaim Refused(BingoClaimOutcome outcome) =>
        outcome == BingoClaimOutcome.Claimed
            ? throw new ArgumentOutOfRangeException(nameof(outcome), outcome, "A refusal gives a reason.")
            : new(outcome, [], new HashSet<InventoryKind>(), null);
}
