using OpenTaan.GameServer.Bingo;
using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Inventories;
using OpenTaan.GameServer.Shop;

namespace OpenTaan.GameServer.Characters;

/// <remarks>
/// A purchase is made under the store's one lock, so no two purchases spend the same
/// balance. Memory keeps no record of purchases: what was paid goes with the process.
/// </remarks>
public sealed partial class InMemoryCharacterStore : IShopStore
{
    public ValueTask<PurchaseResult> BuyAsync(uint characterId, ShopRow row, IReadOnlyList<ItemGrant> grants,
        BingoRewardDefinition? cardReward, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (cardReward is null != row.BingoCardId is null)
        {
            throw new ArgumentException("A bingo card has a reward, and nothing else does.", nameof(cardReward));
        }

        lock (_lock)
        {
            if (!_characters.TryGetValue(characterId, out var character))
            {
                return ValueTask.FromResult(PurchaseResult.Refused(PurchaseOutcome.NoSuchCharacter));
            }

            if (character.Info.Level < row.MinimumLevel)
            {
                return ValueTask.FromResult(PurchaseResult.Refused(PurchaseOutcome.LevelTooLow));
            }

            var balance = row.Currency switch
            {
                ShopCurrency.Gold => character.Info.Gold,
                ShopCurrency.LeagueMoney => character.Info.LeagueMoney,
                _ => AccountStore?.CashOf(character.AccountId) ?? 0,
            };
            if (balance < row.Price)
            {
                return ValueTask.FromResult(PurchaseResult.Refused(PurchaseOutcome.NotEnoughMoney));
            }

            if (row.BingoCardId is not null && CardsOf(characterId).Length >= BingoRules.MostCards)
            {
                return ValueTask.FromResult(PurchaseResult.Refused(PurchaseOutcome.BingoCardsFull));
            }

            if (GiveLocked(characterId, grants, now) is not { } placement)
            {
                return ValueTask.FromResult(PurchaseResult.Refused(PurchaseOutcome.InventoryFull));
            }

            var left = balance - row.Price;
            switch (row.Currency)
            {
                case ShopCurrency.Gold:
                    _characters[characterId] = character with { Info = character.Info with { Gold = left } };
                    break;
                case ShopCurrency.LeagueMoney:
                    _characters[characterId] = character with { Info = character.Info with { LeagueMoney = left } };
                    break;
                default:
                    AccountStore!.SpendCash(character.AccountId, row.Price);
                    break;
            }

            var card = row.BingoCardId is { } cardDefId ? AddCardLocked(characterId, cardDefId, cardReward!) : null;
            uint? goldAfterGift = null;
            if (row.GivenGold is { } given)
            {
                var paid = _characters[characterId];
                goldAfterGift = CharacterProgress.Of(paid.Info).WithGold(given).Gold;
                _characters[characterId] = paid with { Info = paid.Info with { Gold = goldAfterGift.Value } };
            }

            return ValueTask.FromResult(
                new PurchaseResult(PurchaseOutcome.Bought, left, ItemsOf(characterId), placement.Changed, card, goldAfterGift));
        }
    }
}
