using OpenTaan.GameServer.Bingo;
using OpenTaan.GameServer.DataSub;

namespace OpenTaan.GameServer.Characters;

public sealed partial class InMemoryCharacterStore : IBingoStore
{
    private readonly Dictionary<uint, List<StoredBingoCard>> _bingoCards = [];
    private uint _nextBingoCardId = 1;

    public ValueTask<IReadOnlyList<StoredBingoCard>> ReadCardsAsync(uint characterId, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            return ValueTask.FromResult<IReadOnlyList<StoredBingoCard>>(CardsOf(characterId));
        }
    }

    public ValueTask<bool> DeleteCardAsync(uint characterId, uint cardId, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            return ValueTask.FromResult(_bingoCards.TryGetValue(characterId, out var cards) && cards.RemoveAll(card => card.CardId == cardId) > 0);
        }
    }

    // A character's cards, in the order they were bought.
    private StoredBingoCard[] CardsOf(uint characterId) => _bingoCards.TryGetValue(characterId, out var cards) ? [.. cards] : [];

    private StoredBingoCard AddCardLocked(uint characterId, uint cardDefId, BingoRewardDefinition reward)
    {
        var card = new StoredBingoCard(_nextBingoCardId++, cardDefId, reward);
        if (!_bingoCards.TryGetValue(characterId, out var cards))
        {
            _bingoCards.Add(characterId, cards = []);
        }

        cards.Add(card);
        return card;
    }
}
