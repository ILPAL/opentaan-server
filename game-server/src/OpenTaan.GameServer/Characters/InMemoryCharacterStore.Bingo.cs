using OpenTaan.GameServer.Bingo;
using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Inventories;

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

    public ValueTask<BingoFill?> FillCellAsync(uint characterId, uint cardId, BingoCellDefinition cell, BingoMaterial material,
        DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cell);

        lock (_lock)
        {
            var owned = ItemsOf(characterId);
            if (CardsOf(characterId).FirstOrDefault(card => card.CardId == cardId) is not { } card
                || BingoRules.IsFull(cell, card.FilledCells)
                || BingoRules.Take(owned, material, cell, now) is not { } use)
            {
                return ValueTask.FromResult<BingoFill?>(null);
            }

            TakeLocked(characterId, owned, use);
            var filled = card with { FilledCells = [.. card.FilledCells.Append(cell.Position).Order()] };
            var cards = _bingoCards[characterId];
            cards[cards.IndexOf(card)] = filled;
            return ValueTask.FromResult<BingoFill?>(new BingoFill(filled, ItemsOf(characterId), new HashSet<InventoryKind> { use.Item.Place.Kind }));
        }
    }

    // Memory keeps no record of claims, as it keeps none of purchases.
    public ValueTask<BingoClaim> ClaimAsync(uint characterId, uint cardId, BingoCardDefinition definition, IReadOnlyList<ItemGrant> grants,
        DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(definition);

        lock (_lock)
        {
            if (CardsOf(characterId).FirstOrDefault(card => card.CardId == cardId) is not { } card)
            {
                return ValueTask.FromResult(BingoClaim.Refused(BingoClaimOutcome.NoSuchCard));
            }

            if (!BingoRules.IsComplete(definition, card.FilledCells))
            {
                return ValueTask.FromResult(BingoClaim.Refused(BingoClaimOutcome.NotComplete));
            }

            if (GiveLocked(characterId, grants, now) is not { } placement)
            {
                return ValueTask.FromResult(BingoClaim.Refused(BingoClaimOutcome.InventoryFull));
            }

            var character = _characters[characterId];
            var progress = BingoRules.Pay(CharacterProgress.Of(character.Info), card.Reward);
            if (progress is { } paid)
            {
                _characters[characterId] = character.WithProgress(paid);
            }

            _bingoCards[characterId].Remove(card);
            return ValueTask.FromResult(new BingoClaim(BingoClaimOutcome.Claimed, ItemsOf(characterId), placement.Changed, progress) { LevelBefore = character.Info.Level });
        }
    }

    // A character's cards, in the order they were bought.
    private StoredBingoCard[] CardsOf(uint characterId) => _bingoCards.TryGetValue(characterId, out var cards) ? [.. cards] : [];

    private StoredBingoCard AddCardLocked(uint characterId, uint cardDefId, BingoRewardDefinition reward)
    {
        var card = new StoredBingoCard(_nextBingoCardId++, cardDefId, reward, []);
        if (!_bingoCards.TryGetValue(characterId, out var cards))
        {
            _bingoCards.Add(characterId, cards = []);
        }

        cards.Add(card);
        return card;
    }
}
