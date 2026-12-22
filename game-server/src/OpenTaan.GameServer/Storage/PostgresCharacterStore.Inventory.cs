using Npgsql;
using OpenTaan.GameServer.Inventories;

namespace OpenTaan.GameServer.Storage;

/// <remarks>
/// Every change to a character's items locks its row, as a gold payment does, so that
/// two changes, or a grant and the payment for it, read and place the items one after
/// the other.
/// </remarks>
public sealed partial class PostgresCharacterStore : IInventoryStore
{
    private const string ItemsSql =
        "SELECT item_uid, kind, position, item_id, quantity, expires_at, variant1, variant2, variant3 " +
        "FROM character_items WHERE character_id = $1 ORDER BY kind, position";

    private const string LockItemOwnerSql = "SELECT 1 FROM characters WHERE character_id = $1 FOR UPDATE";

    private const string MoveItemSql =
        "UPDATE character_items SET kind = $3, position = $4 WHERE character_id = $1 AND item_uid = $2";

    private const string MergeItemSql =
        "UPDATE character_items SET quantity = $3 WHERE character_id = $1 AND item_uid = $2";

    private const string InsertItemSql =
        "INSERT INTO character_items (character_id, kind, position, item_id, quantity, expires_at, variant1, variant2, variant3) " +
        "VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9)";

    // The same rule as InventoryRules.HasExpired, and the same order as ItemsSql.
    private const string RemoveExpiredSql =
        "WITH removed AS (DELETE FROM character_items WHERE character_id = $1 AND expires_at <= $2 " +
        "RETURNING item_uid, kind, position, item_id, quantity, expires_at, variant1, variant2, variant3) " +
        "SELECT item_uid, kind, position, item_id, quantity, expires_at, variant1, variant2, variant3 FROM removed ORDER BY kind, position";

    public async ValueTask<IReadOnlyList<StoredItem>> ReadItemsAsync(uint characterId, CancellationToken cancellationToken)
    {
        await using var command = database.CreateCommand(ItemsSql).With((long)characterId);
        return await ReadItemsAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask<GrantResult> GrantAsync(uint characterId, IReadOnlyList<ItemGrant> grants, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (await ScalarAsync(connection, transaction, LockItemOwnerSql, cancellationToken, (long)characterId).ConfigureAwait(false) is null)
        {
            return GrantResult.Refused(GrantOutcome.NoSuchCharacter);
        }

        if (await GiveLockedAsync(connection, transaction, characterId, grants, now, cancellationToken).ConfigureAwait(false) is not { } placement)
        {
            return GrantResult.Refused(GrantOutcome.InventoryFull);
        }

        await using var after = Command(connection, transaction, ItemsSql, [(long)characterId]);
        var items = await ReadItemsAsync(after, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new GrantResult(GrantOutcome.Granted, items, placement.Changed);
    }

    // Gives a character whose row the transaction has locked grants, or nothing when they
    // do not all fit, and returns where they went.
    private static async Task<Placement?> GiveLockedAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        uint characterId, IReadOnlyList<ItemGrant> grants, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var owned = Command(connection, transaction, ItemsSql, [(long)characterId]);
        if (InventoryRules.Place(await ReadItemsAsync(owned, cancellationToken).ConfigureAwait(false), grants, now) is not { } placement)
        {
            return null;
        }

        // Moved first: every place a move takes was free before the grant, and every new
        // item's place is free once the moves are made.
        foreach (var move in placement.Moved)
        {
            await ExecuteAsync(connection, transaction, MoveItemSql, cancellationToken,
                (long)characterId, (long)move.ItemUid, (short)move.To.Kind, (short)move.To.Position).ConfigureAwait(false);
        }

        foreach (var merge in placement.Merged)
        {
            await ExecuteAsync(connection, transaction, MergeItemSql, cancellationToken,
                (long)characterId, (long)merge.ItemUid, (int)merge.Quantity).ConfigureAwait(false);
        }

        foreach (var (place, details) in placement.Added)
        {
            await ExecuteAsync(connection, transaction, InsertItemSql, cancellationToken,
                (long)characterId, (short)place.Kind, (short)place.Position, (long)details.ItemId, (int)details.Quantity,
                details.ExpiresAt is { } expiry ? (object)expiry.ToUniversalTime() : DBNull.Value,
                (int)details.Variant1, (int)details.Variant2, (int)details.Variant3).ConfigureAwait(false);
        }

        return placement;
    }

    public async ValueTask<ExpiryResult> RemoveExpiredAsync(uint characterId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (await ScalarAsync(connection, transaction, LockItemOwnerSql, cancellationToken, (long)characterId).ConfigureAwait(false) is null)
        {
            return new ExpiryResult([], []);
        }

        await using var remove = Command(connection, transaction, RemoveExpiredSql, [(long)characterId, now.ToUniversalTime()]);
        var removed = await ReadItemsAsync(remove, cancellationToken).ConfigureAwait(false);
        await using var after = Command(connection, transaction, ItemsSql, [(long)characterId]);
        var items = await ReadItemsAsync(after, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new ExpiryResult(removed, items);
    }

    private static async Task<List<StoredItem>> ReadItemsAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var items = new List<StoredItem>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            items.Add(new StoredItem(
                checked((ulong)reader.GetInt64(0)),
                new ItemPlace((InventoryKind)reader.GetInt16(1), checked((byte)reader.GetInt16(2))),
                new ItemDetails(
                    reader.Unsigned(3),
                    reader.UnsignedShort(4),
                    reader.IsDBNull(5) ? null : reader.GetFieldValue<DateTimeOffset>(5),
                    reader.UnsignedShort(6),
                    reader.UnsignedShort(7),
                    reader.UnsignedShort(8))));
        }

        return items;
    }
}
