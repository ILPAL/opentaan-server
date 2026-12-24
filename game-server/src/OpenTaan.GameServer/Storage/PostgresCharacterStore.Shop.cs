using Npgsql;
using OpenTaan.GameServer.Bingo;
using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Inventories;
using OpenTaan.GameServer.Shop;

namespace OpenTaan.GameServer.Storage;

/// <remarks>
/// A purchase locks its character's row, and for cash its account's row after it, so that
/// no two purchases spend the same balance or pass the most bingo cards a character can
/// have, and no purchase gives anything unpaid for. It charges, gives the items, the card and the gold
/// and records what it cost in one transaction.
/// </remarks>
public sealed partial class PostgresCharacterStore : IShopStore
{
    private const string LockBuyerSql = "SELECT account_id, gold, league_money, level FROM characters WHERE character_id = $1 FOR UPDATE";

    private const string LockCashSql = "SELECT cash FROM accounts WHERE account_id = $1 FOR UPDATE";

    private const string SpendGoldSql = "UPDATE characters SET gold = gold - $2 WHERE character_id = $1";

    private const string SpendLeagueMoneySql = "UPDATE characters SET league_money = league_money - $2 WHERE character_id = $1";

    private const string SpendCashSql = "UPDATE accounts SET cash = cash - $2 WHERE account_id = $1";

    private const string GiveGoldSql =
        "UPDATE characters SET gold = LEAST(4294967295, gold + $2) WHERE character_id = $1 RETURNING gold";

    private const string RecordPurchaseSql =
        "INSERT INTO character_purchases (account_id, character_id, shop_item_id, currency, price, balance_after, bought_at, bingo_card_def_id, given_gold) " +
        "VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9) RETURNING purchase_id";

    private const string RecordPurchaseItemSql =
        "INSERT INTO character_purchase_items (purchase_id, line, item_id, quantity, days) VALUES ($1, $2, $3, $4, $5)";

    public async ValueTask<PurchaseResult> BuyAsync(uint characterId, ShopRow row, IReadOnlyList<ItemGrant> grants,
        BingoRewardDefinition? cardReward, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (cardReward is null != row.BingoCardId is null)
        {
            throw new ArgumentException("A bingo card has a reward, and nothing else does.", nameof(cardReward));
        }

        await using var connection = await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (await LockBuyerAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false) is not { } buyer)
        {
            return PurchaseResult.Refused(PurchaseOutcome.NoSuchCharacter);
        }

        if (buyer.Level < row.MinimumLevel)
        {
            return PurchaseResult.Refused(PurchaseOutcome.LevelTooLow);
        }

        var balance = row.Currency switch
        {
            ShopCurrency.Gold => buyer.Gold,
            ShopCurrency.LeagueMoney => buyer.LeagueMoney,
            _ => checked((uint)(long)(await ScalarAsync(connection, transaction, LockCashSql, cancellationToken, (long)buyer.AccountId)
                .ConfigureAwait(false))!),
        };
        if (balance < row.Price)
        {
            return PurchaseResult.Refused(PurchaseOutcome.NotEnoughMoney);
        }

        StoredBingoCard? card = null;
        if (row.BingoCardId is { } cardDefId)
        {
            if (await CountCardsLockedAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false) >= BingoRules.MostCards)
            {
                return PurchaseResult.Refused(PurchaseOutcome.BingoCardsFull);
            }

            card = await AddCardLockedAsync(connection, transaction, characterId, cardDefId, cardReward!, now, cancellationToken).ConfigureAwait(false);
        }

        if (await GiveLockedAsync(connection, transaction, characterId, grants, now, cancellationToken).ConfigureAwait(false) is not { } placement)
        {
            return PurchaseResult.Refused(PurchaseOutcome.InventoryFull);
        }

        var (spend, payer) = row.Currency switch
        {
            ShopCurrency.Gold => (SpendGoldSql, (long)characterId),
            ShopCurrency.LeagueMoney => (SpendLeagueMoneySql, (long)characterId),
            _ => (SpendCashSql, (long)buyer.AccountId),
        };
        await ExecuteAsync(connection, transaction, spend, cancellationToken, payer, (long)row.Price).ConfigureAwait(false);

        uint? goldAfterGift = row.GivenGold is { } given
            ? checked((uint)(long)(await ScalarAsync(connection, transaction, GiveGoldSql, cancellationToken, (long)characterId, (long)given)
                .ConfigureAwait(false))!)
            : null;

        var left = balance - row.Price;
        var purchaseId = (long)(await ScalarAsync(connection, transaction, RecordPurchaseSql, cancellationToken,
            (long)buyer.AccountId, (long)characterId, (long)row.ShopItemId, CurrencyName(row.Currency), (long)row.Price, (long)left,
            now.ToUniversalTime(), row.BingoCardId is { } soldCard ? (object)(long)soldCard : DBNull.Value,
            row.GivenGold is { } recorded ? (object)(long)recorded : DBNull.Value).ConfigureAwait(false))!;
        for (var line = 0; line < row.Items.Count; line++)
        {
            var item = row.Items[line];
            await ExecuteAsync(connection, transaction, RecordPurchaseItemSql, cancellationToken,
                purchaseId, (short)line, (long)item.ItemId, (int)item.Quantity,
                item.Days is { } days ? (object)(int)days : DBNull.Value).ConfigureAwait(false);
        }

        var items = await ReadLockedAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new PurchaseResult(PurchaseOutcome.Bought, left, items, placement.Changed, card, goldAfterGift);
    }

    // How the record of a purchase names the currency it was paid in.
    private static string CurrencyName(ShopCurrency currency) => currency switch
    {
        ShopCurrency.Gold => "gold",
        ShopCurrency.Cash => "cash",
        ShopCurrency.LeagueMoney => "league_money",
        _ => throw new ArgumentOutOfRangeException(nameof(currency), currency, "The client has no such currency."),
    };

    private static async Task<Buyer?> LockBuyerAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, uint characterId,
        CancellationToken cancellationToken)
    {
        await using var command = Command(connection, transaction, LockBuyerSql, [(long)characterId]);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new Buyer(reader.Unsigned(0), reader.Unsigned(1), reader.Unsigned(2), reader.UnsignedShort(3))
            : null;
    }

    // The character buying, as its locked row has it.
    private sealed record Buyer(uint AccountId, uint Gold, uint LeagueMoney, ushort Level);
}
