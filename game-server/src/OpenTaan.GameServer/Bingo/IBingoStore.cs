using OpenTaan.GameServer.DataSub;

namespace OpenTaan.GameServer.Bingo;

/// <summary>Keeps the bingo cards each character owns. A card is bought through <see cref="Shop.IShopStore"/>.</summary>
public interface IBingoStore
{
    /// <summary>The cards a character owns, the one bought first first; none for a character that does not exist.</summary>
    ValueTask<IReadOnlyList<StoredBingoCard>> ReadCardsAsync(uint characterId, CancellationToken cancellationToken);

    /// <summary>Takes a card from a character for good.</summary>
    /// <returns>Whether the character owned it.</returns>
    ValueTask<bool> DeleteCardAsync(uint characterId, uint cardId, CancellationToken cancellationToken);
}

/// <summary>A bingo card a character owns.</summary>
/// <param name="CardId">Its id, which no other card of any character has.</param>
/// <param name="CardDefId">Which card of the client's bingo card table it is.</param>
/// <param name="Reward">What it gives once complete, drawn when it was bought.</param>
public sealed record StoredBingoCard(uint CardId, uint CardDefId, BingoRewardDefinition Reward);
