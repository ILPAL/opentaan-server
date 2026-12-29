using Npgsql;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Inventories;
using OpenTaan.Protocol.Items;

namespace OpenTaan.GameServer.Storage;

/// <remarks>
/// Every change to a character's items locks its row, as a gold payment does, so that
/// two changes, or a grant and the payment for it, read and place the items one after
/// the other. A rename with an item is one of them; which of two renames to one name
/// takes it is the name's unique index to decide, as for two creations.
/// </remarks>
public sealed partial class PostgresCharacterStore : IInventoryStore
{
    private const string ItemsSql =
        "SELECT item_uid, kind, position, item_id, quantity, expires_at, variant1, variant2, variant3, option_types, option_values " +
        "FROM character_items WHERE character_id = $1 ORDER BY kind, position";

    private const string LockItemOwnerSql = "SELECT 1 FROM characters WHERE character_id = $1 FOR UPDATE";

    // Every item in one statement: the position each takes may be one another leaves, as
    // when two swap, and the schema checks no two share one only once the statement ends.
    private const string MoveItemsSql =
        "UPDATE character_items AS item SET kind = moved.kind, position = moved.position " +
        "FROM unnest($2::bigint[], $3::smallint[], $4::smallint[]) AS moved (item_uid, kind, position) " +
        "WHERE item.character_id = $1 AND item.item_uid = moved.item_uid";

    private const string DropItemSql = "DELETE FROM character_items WHERE character_id = $1 AND item_uid = $2";

    private const string SetQuantitySql =
        "UPDATE character_items SET quantity = $3 WHERE character_id = $1 AND item_uid = $2";

    private const string LockNamedItemOwnerSql = "SELECT name FROM characters WHERE character_id = $1 FOR UPDATE";

    private const string RenameSql = "UPDATE characters SET name = $2, name_key = $3 WHERE character_id = $1";

    private const string LockSoulPointsSql = "SELECT soul_points FROM characters WHERE character_id = $1 FOR UPDATE";

    private const string SetSoulPointsSql = "UPDATE characters SET soul_points = $2 WHERE character_id = $1";

    private const string InsertItemSql =
        "INSERT INTO character_items (character_id, kind, position, item_id, quantity, expires_at, " +
        "variant1, variant2, variant3, option_types, option_values) " +
        "VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11)";

    // Only an item with none yet: of two connections that give one item abilities, the first does.
    private const string GiveOptionsSql =
        "UPDATE character_items SET option_types = $3, option_values = $4 WHERE character_id = $1 AND item_uid = $2 AND option_types IS NULL";

    // The same rule as InventoryRules.HasExpired, and the same order as ItemsSql.
    private const string RemoveExpiredSql =
        "WITH removed AS (DELETE FROM character_items WHERE character_id = $1 AND expires_at <= $2 " +
        "RETURNING item_uid, kind, position, item_id, quantity, expires_at, variant1, variant2, variant3, option_types, option_values) " +
        "SELECT item_uid, kind, position, item_id, quantity, expires_at, variant1, variant2, variant3, option_types, option_values " +
        "FROM removed ORDER BY kind, position";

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

        var items = await ReadLockedAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new GrantResult(GrantOutcome.Granted, items, placement.Changed);
    }

    // Gives a character whose row the transaction has locked grants, or nothing when they
    // do not all fit, and returns where they went.
    private static async Task<Placement?> GiveLockedAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        uint characterId, IReadOnlyList<ItemGrant> grants, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var owned = await ReadLockedAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false);
        if (InventoryRules.Place(owned, grants, now) is not { } placement)
        {
            return null;
        }

        await ApplyLockedAsync(connection, transaction, characterId, placement, cancellationToken).ConfigureAwait(false);
        return placement;
    }

    public async ValueTask<InventoryChange> MoveAsync(uint characterId, SeenItem item, ItemPlace destination, uint destinationItemId,
        CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (await ScalarAsync(connection, transaction, LockItemOwnerSql, cancellationToken, (long)characterId).ConfigureAwait(false) is null)
        {
            return InventoryChange.Refused(ChangeOutcome.NoSuchCharacter);
        }

        var owned = await ReadLockedAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false);
        if (InventoryRules.Move(owned, item, destination, destinationItemId) is not { } placement)
        {
            return InventoryChange.Refused(ChangeOutcome.NotAsSeen);
        }

        await ApplyLockedAsync(connection, transaction, characterId, placement, cancellationToken).ConfigureAwait(false);
        var items = await ReadLockedAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new InventoryChange(ChangeOutcome.Done, items, placement.Changed);
    }

    public async ValueTask<InventoryChange> DropAsync(uint characterId, SeenItem item, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (await ScalarAsync(connection, transaction, LockItemOwnerSql, cancellationToken, (long)characterId).ConfigureAwait(false) is null)
        {
            return InventoryChange.Refused(ChangeOutcome.NoSuchCharacter);
        }

        var owned = await ReadLockedAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false);
        if (InventoryRules.Drop(owned, item) is not { } dropped)
        {
            return InventoryChange.Refused(ChangeOutcome.NotAsSeen);
        }

        await ExecuteAsync(connection, transaction, DropItemSql, cancellationToken, (long)characterId, (long)dropped.ItemUid).ConfigureAwait(false);
        var items = await ReadLockedAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new InventoryChange(ChangeOutcome.Done, items, new HashSet<InventoryKind> { dropped.Place.Kind });
    }

    public async ValueTask<RenameResult> RenameAsync(uint characterId, UsedItem item, string name, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(name);

        await using var connection = await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (await ScalarAsync(connection, transaction, LockNamedItemOwnerSql, cancellationToken, (long)characterId).ConfigureAwait(false)
            is not string current)
        {
            return RenameResult.Refused(RenameOutcome.NoSuchCharacter);
        }

        var owned = await ReadLockedAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false);
        if (InventoryRules.Use(owned, item) is not { } use)
        {
            return RenameResult.Refused(RenameOutcome.NotAsSeen);
        }

        if (InventoryRules.HasExpired(use.Item.Details, now))
        {
            return RenameResult.Refused(RenameOutcome.Expired);
        }

        if (!CharacterNames.IsNewName(current, name))
        {
            return RenameResult.Refused(RenameOutcome.NameTaken);
        }

        try
        {
            await ExecuteAsync(connection, transaction, RenameSql, cancellationToken, (long)characterId, name, CharacterNames.KeyOf(name))
                .ConfigureAwait(false);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation && exception.ConstraintName == NameIndex)
        {
            // Another character has the name, or is taking it in a transaction still open,
            // which the index waits for.
            return RenameResult.Refused(RenameOutcome.NameTaken);
        }

        await TakeLockedAsync(connection, transaction, characterId, use, cancellationToken).ConfigureAwait(false);

        var items = await ReadLockedAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new RenameResult(RenameOutcome.Renamed, items, new HashSet<InventoryKind> { item.Kind });
    }

    public async ValueTask<SoulPointsResult> AddSoulPointsAsync(uint characterId, UsedItem item, uint points, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (await ScalarAsync(connection, transaction, LockSoulPointsSql, cancellationToken, (long)characterId).ConfigureAwait(false)
            is not long current)
        {
            return SoulPointsResult.Refused(SoulPointsOutcome.NoSuchCharacter);
        }

        var owned = await ReadLockedAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false);
        if (InventoryRules.Use(owned, item) is not { } use)
        {
            return SoulPointsResult.Refused(SoulPointsOutcome.NotAsSeen);
        }

        if (InventoryRules.HasExpired(use.Item.Details, now))
        {
            return SoulPointsResult.Refused(SoulPointsOutcome.Expired);
        }

        if (InventoryRules.WithSoulPoints(checked((uint)current), points) is not { } balance)
        {
            return SoulPointsResult.Refused(SoulPointsOutcome.Full);
        }

        await ExecuteAsync(connection, transaction, SetSoulPointsSql, cancellationToken, (long)characterId, (long)balance).ConfigureAwait(false);
        await TakeLockedAsync(connection, transaction, characterId, use, cancellationToken).ConfigureAwait(false);

        var items = await ReadLockedAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new SoulPointsResult(SoulPointsOutcome.Added, items, new HashSet<InventoryKind> { item.Kind });
    }

    // Takes what is used of a stack from a character whose row the transaction has locked.
    private static Task TakeLockedAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, uint characterId, ItemUse use,
        CancellationToken cancellationToken) =>
        use.Left > 0
            ? ExecuteAsync(connection, transaction, SetQuantitySql, cancellationToken, (long)characterId, (long)use.Item.ItemUid, (int)use.Left)
            : ExecuteAsync(connection, transaction, DropItemSql, cancellationToken, (long)characterId, (long)use.Item.ItemUid);

    // Makes the changes of placement to the items of a character whose row the transaction has locked.
    private static async Task ApplyLockedAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        uint characterId, Placement placement, CancellationToken cancellationToken)
    {
        // Moved first: every new item's place is free once the moves are made.
        if (placement.Moved.Count > 0)
        {
            await ExecuteAsync(connection, transaction, MoveItemsSql, cancellationToken,
                (long)characterId,
                placement.Moved.Select(move => (long)move.ItemUid).ToArray(),
                placement.Moved.Select(move => (short)move.To.Kind).ToArray(),
                placement.Moved.Select(move => (short)move.To.Position).ToArray()).ConfigureAwait(false);
        }

        foreach (var merge in placement.Merged)
        {
            await ExecuteAsync(connection, transaction, SetQuantitySql, cancellationToken,
                (long)characterId, (long)merge.ItemUid, (int)merge.Quantity).ConfigureAwait(false);
        }

        foreach (var (place, details) in placement.Added)
        {
            await ExecuteAsync(connection, transaction, InsertItemSql, cancellationToken,
                (long)characterId, (short)place.Kind, (short)place.Position, (long)details.ItemId, (int)details.Quantity,
                details.ExpiresAt is { } expiry ? (object)expiry.ToUniversalTime() : DBNull.Value,
                (int)details.Variant1, (int)details.Variant2, (int)details.Variant3,
                Rows.OptionTypes(details.Options), Rows.OptionValues(details.Options)).ConfigureAwait(false);
        }
    }

    // The items of a character, read in the transaction that has locked its row.
    private static async Task<List<StoredItem>> ReadLockedAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        uint characterId, CancellationToken cancellationToken)
    {
        await using var command = Command(connection, transaction, ItemsSql, [(long)characterId]);
        return await ReadItemsAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask<IReadOnlyList<StoredItem>> GiveOptionsAsync(uint characterId, IReadOnlyDictionary<ulong, OptionList> options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);

        await using var connection = await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (await ScalarAsync(connection, transaction, LockItemOwnerSql, cancellationToken, (long)characterId).ConfigureAwait(false) is null)
        {
            return [];
        }

        foreach (var (itemUid, given) in options)
        {
            await ExecuteAsync(connection, transaction, GiveOptionsSql, cancellationToken,
                (long)characterId, (long)itemUid, Rows.OptionTypes(given), Rows.OptionValues(given)).ConfigureAwait(false);
        }

        var items = await ReadLockedAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return items;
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
        var items = await ReadLockedAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false);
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
                    reader.UnsignedShort(8),
                    reader.Options(typesColumn: 9, valuesColumn: 10))));
        }

        return items;
    }
}
