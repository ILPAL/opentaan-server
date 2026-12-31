using Npgsql;
using OpenTaan.GameServer.Bingo;
using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Inventories;
using OpenTaan.Protocol.Bingo;

namespace OpenTaan.GameServer.Storage;

/// <remarks>
/// Every change to a character's cards locks its row, as a change to its items does, so that
/// no two purchases pass the most cards a character can have, no two fills take one cell or
/// one material, and no card gives its reward twice.
/// </remarks>
public sealed partial class PostgresCharacterStore : IBingoStore
{
    private const string CardsSql =
        "SELECT card_id, card_def_id, reward_kind, reward_item_or_amount, reward_weight, reward_quantity, " +
        "reward_variant1, reward_variant2, reward_variant3, reward_days, reward_expires, " +
        "ARRAY(SELECT position FROM character_bingo_cells AS cell WHERE cell.card_id = card.card_id ORDER BY position) " +
        "FROM character_bingo_cards AS card WHERE character_id = $1 ORDER BY card_id";

    private const string CountCardsSql = "SELECT count(*) FROM character_bingo_cards WHERE character_id = $1";

    private const string AddCardSql =
        "INSERT INTO character_bingo_cards (character_id, card_def_id, reward_kind, reward_item_or_amount, reward_weight, reward_quantity, " +
        "reward_variant1, reward_variant2, reward_variant3, reward_days, reward_expires, bought_at) " +
        "VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12) RETURNING card_id";

    private const string DeleteCardSql = "DELETE FROM character_bingo_cards WHERE character_id = $1 AND card_id = $2";

    private const string FillCellSql = "INSERT INTO character_bingo_cells (card_id, position, filled_at) VALUES ($1, $2, $3)";

    private const string RecordClaimSql =
        "INSERT INTO character_bingo_claims (account_id, character_id, card_id, card_def_id, reward_kind, reward_item_or_amount, " +
        "reward_quantity, claimed_at) VALUES ($1, $2, $3, $4, $5, $6, $7, $8)";

    public async ValueTask<IReadOnlyList<StoredBingoCard>> ReadCardsAsync(uint characterId, CancellationToken cancellationToken)
    {
        await using var command = database.CreateCommand(CardsSql).With((long)characterId);
        return await ReadCardsAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask<bool> DeleteCardAsync(uint characterId, uint cardId, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await ScalarAsync(connection, transaction, LockItemOwnerSql, cancellationToken, (long)characterId).ConfigureAwait(false);
        await using var delete = Command(connection, transaction, DeleteCardSql, [(long)characterId, (long)cardId]);
        var deleted = await delete.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0;
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return deleted;
    }

    public async ValueTask<BingoFill?> FillCellAsync(uint characterId, uint cardId, BingoCellDefinition cell, BingoMaterial material,
        DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cell);

        await using var connection = await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await ScalarAsync(connection, transaction, LockItemOwnerSql, cancellationToken, (long)characterId).ConfigureAwait(false);
        var owned = await ReadLockedAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false);
        if (await FindCardLockedAsync(connection, transaction, characterId, cardId, cancellationToken).ConfigureAwait(false) is not { } card
            || BingoRules.IsFull(cell, card.FilledCells)
            || BingoRules.Take(owned, material, cell, now) is not { } use)
        {
            return null;
        }

        await TakeLockedAsync(connection, transaction, characterId, use, cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(connection, transaction, FillCellSql, cancellationToken, (long)cardId, (short)cell.Position, now.ToUniversalTime())
            .ConfigureAwait(false);
        var items = await ReadLockedAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new BingoFill(
            card with { FilledCells = [.. card.FilledCells.Append(cell.Position).Order()] },
            items,
            new HashSet<InventoryKind> { use.Item.Place.Kind });
    }

    public async ValueTask<BingoClaim> ClaimAsync(uint characterId, uint cardId, BingoCardDefinition definition, IReadOnlyList<ItemGrant> grants,
        DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(definition);

        await using var connection = await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (await LockBuyerAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false) is not { } owner
            || await FindCardLockedAsync(connection, transaction, characterId, cardId, cancellationToken).ConfigureAwait(false) is not { } card)
        {
            return BingoClaim.Refused(BingoClaimOutcome.NoSuchCard);
        }

        if (!BingoRules.IsComplete(definition, card.FilledCells))
        {
            return BingoClaim.Refused(BingoClaimOutcome.NotComplete);
        }

        if (await GiveLockedAsync(connection, transaction, characterId, grants, now, cancellationToken).ConfigureAwait(false) is not { } placement)
        {
            return BingoClaim.Refused(BingoClaimOutcome.InventoryFull);
        }

        // The row is locked, so it is there.
        var before = (await ProgressAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false))!.Value;
        var progress = BingoRules.Pay(before, card.Reward);
        if (progress is { } paid)
        {
            await UpdateProgressAsync(connection, transaction, characterId, paid, cancellationToken).ConfigureAwait(false);
        }

        await ExecuteAsync(connection, transaction, DeleteCardSql, cancellationToken, (long)characterId, (long)cardId).ConfigureAwait(false);
        await ExecuteAsync(connection, transaction, RecordClaimSql, cancellationToken,
            (long)owner.AccountId, (long)characterId, (long)cardId, (long)card.CardDefId, (short)card.Reward.Kind,
            (long)card.Reward.ItemIdOrAmount, (long)card.Reward.Quantity, now.ToUniversalTime()).ConfigureAwait(false);
        var items = await ReadLockedAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new BingoClaim(BingoClaimOutcome.Claimed, items, placement.Changed, progress) { LevelBefore = before.Level };
    }

    // A card of a character whose row the transaction has locked, or null when it owns no such card.
    private static async Task<StoredBingoCard?> FindCardLockedAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        uint characterId, uint cardId, CancellationToken cancellationToken)
    {
        await using var command = Command(connection, transaction, CardsSql, [(long)characterId]);
        var cards = await ReadCardsAsync(command, cancellationToken).ConfigureAwait(false);
        return cards.Find(card => card.CardId == cardId);
    }

    private static async Task<List<StoredBingoCard>> ReadCardsAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var cards = new List<StoredBingoCard>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            cards.Add(new StoredBingoCard(
                reader.Unsigned(0),
                reader.Unsigned(1),
                new BingoRewardDefinition(
                    (BingoRewardKind)reader.GetInt16(2),
                    reader.Unsigned(3),
                    reader.Unsigned(4),
                    reader.Unsigned(5),
                    reader.Unsigned(6),
                    reader.Unsigned(7),
                    reader.Unsigned(8),
                    reader.IsDBNull(9) ? null : reader.UnsignedShort(9),
                    reader.IsDBNull(10) ? null : reader.GetDateTime(10)),
                [.. reader.GetFieldValue<short[]>(11).Select(position => checked((byte)position))]));
        }

        return cards;
    }

    // How many cards a character whose row the transaction has locked owns.
    private static async Task<long> CountCardsLockedAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, uint characterId,
        CancellationToken cancellationToken) =>
        (long)(await ScalarAsync(connection, transaction, CountCardsSql, cancellationToken, (long)characterId).ConfigureAwait(false))!;

    // Gives a character whose row the transaction has locked a card.
    private static async Task<StoredBingoCard> AddCardLockedAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        uint characterId, uint cardDefId, BingoRewardDefinition reward, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var cardId = (long)(await ScalarAsync(connection, transaction, AddCardSql, cancellationToken,
            (long)characterId, (long)cardDefId, (short)reward.Kind, (long)reward.ItemIdOrAmount, (long)reward.Weight, (long)reward.Quantity,
            (long)reward.Variant1, (long)reward.Variant2, (long)reward.Variant3,
            reward.Days is { } days ? (object)(int)days : DBNull.Value,
            reward.Expires is { } expires ? (object)DateTime.SpecifyKind(expires, DateTimeKind.Unspecified) : DBNull.Value,
            now.ToUniversalTime()).ConfigureAwait(false))!;
        return new StoredBingoCard(checked((uint)cardId), cardDefId, reward, []);
    }
}
