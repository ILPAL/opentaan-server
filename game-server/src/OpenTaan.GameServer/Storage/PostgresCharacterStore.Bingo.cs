using Npgsql;
using OpenTaan.GameServer.Bingo;
using OpenTaan.GameServer.DataSub;
using OpenTaan.Protocol.Bingo;

namespace OpenTaan.GameServer.Storage;

/// <remarks>
/// A card is added only by a purchase, which holds its character's row, so no two purchases
/// at once pass the most cards a character can have.
/// </remarks>
public sealed partial class PostgresCharacterStore : IBingoStore
{
    private const string CardsSql =
        "SELECT card_id, card_def_id, reward_kind, reward_item_or_amount, reward_weight, reward_quantity, " +
        "reward_variant1, reward_variant2, reward_variant3, reward_days, reward_expires " +
        "FROM character_bingo_cards WHERE character_id = $1 ORDER BY card_id";

    private const string CountCardsSql = "SELECT count(*) FROM character_bingo_cards WHERE character_id = $1";

    private const string AddCardSql =
        "INSERT INTO character_bingo_cards (character_id, card_def_id, reward_kind, reward_item_or_amount, reward_weight, reward_quantity, " +
        "reward_variant1, reward_variant2, reward_variant3, reward_days, reward_expires, bought_at) " +
        "VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12) RETURNING card_id";

    private const string DeleteCardSql = "DELETE FROM character_bingo_cards WHERE character_id = $1 AND card_id = $2";

    public async ValueTask<IReadOnlyList<StoredBingoCard>> ReadCardsAsync(uint characterId, CancellationToken cancellationToken)
    {
        await using var command = database.CreateCommand(CardsSql).With((long)characterId);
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
                    reader.IsDBNull(10) ? null : reader.GetDateTime(10))));
        }

        return cards;
    }

    public async ValueTask<bool> DeleteCardAsync(uint characterId, uint cardId, CancellationToken cancellationToken)
    {
        await using var command = database.CreateCommand(DeleteCardSql).With((long)characterId).With((long)cardId);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0;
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
        return new StoredBingoCard(checked((uint)cardId), cardDefId, reward);
    }
}
