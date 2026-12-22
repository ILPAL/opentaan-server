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
    public ValueTask<PurchaseResult> BuyAsync(uint characterId, ShopRow row, IReadOnlyList<ItemGrant> grants, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);

        lock (_lock)
        {
            if (!_characters.TryGetValue(characterId, out var character))
            {
                return ValueTask.FromResult(PurchaseResult.Refused(PurchaseOutcome.NoSuchCharacter));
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

            return ValueTask.FromResult(new PurchaseResult(PurchaseOutcome.Bought, left, ItemsOf(characterId), placement.Changed));
        }
    }
}
