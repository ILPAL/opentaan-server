using Npgsql;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Friends;

namespace OpenTaan.GameServer.Storage;

/// <summary>Friend requests and relationships kept in PostgreSQL.</summary>
public sealed class PostgresFriendStore(NpgsqlDataSource database) : IFriendStore
{
    private const string ListSql = """
        SELECT f.record_id, c.character_id, c.name, c.level, f.relationship
        FROM character_friends f
        JOIN characters c ON c.character_id = f.friend_character_id
        WHERE f.owner_character_id = $1
        ORDER BY f.record_id
        """;

    private const string IdByNameSql = "SELECT character_id FROM characters WHERE name_key = $1";

    // All operations affecting a list take its character lock and take both locks in id
    // order. This serializes the capacity check and prevents two inverse calls from
    // creating separate requests. Keep the order used for match payments as well.
    private const string LockCharactersSql = """
        SELECT character_id, name, level FROM characters
        WHERE character_id IN ($1, $2)
        ORDER BY character_id FOR NO KEY UPDATE
        """;

    private const string ReadPairSql = """
        SELECT owner_character_id, record_id, relationship FROM character_friends
        WHERE (owner_character_id = $1 AND friend_character_id = $2)
           OR (owner_character_id = $2 AND friend_character_id = $1)
        """;

    private const string ReadCountsSql = """
        SELECT count(*) FILTER (WHERE owner_character_id = $1),
               count(*) FILTER (WHERE owner_character_id = $2)
        FROM character_friends WHERE owner_character_id IN ($1, $2)
        """;

    private const string InsertPairSql = """
        INSERT INTO character_friends (owner_character_id, friend_character_id, relationship)
        VALUES ($1, $2, $3), ($2, $1, $4)
        RETURNING owner_character_id, record_id
        """;

    private const string ConfirmPairSql = """
        UPDATE character_friends SET relationship = $3
        WHERE record_id IN ($1, $2)
        """;

    private const string DeletePairSql = """
        DELETE FROM character_friends
        WHERE (owner_character_id = $1 AND friend_character_id = $2)
           OR (owner_character_id = $2 AND friend_character_id = $1)
        """;

    private const string UpdateBlockSql = "UPDATE character_friends SET relationship = $2 WHERE record_id = $1";

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<FriendRecord>> ListAsync(uint ownerCharacterId, CancellationToken cancellationToken)
    {
        await using var command = database.CreateCommand(ListSql).With((long)ownerCharacterId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var records = new List<FriendRecord>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            records.Add(new FriendRecord(reader.Unsigned(0), reader.Unsigned(1), reader.GetString(2),
                reader.UnsignedShort(3), (FriendRelationship)reader.GetInt16(4)));
        }

        return records;
    }

    /// <inheritdoc/>
    public async ValueTask<FriendChange> RequestAsync(uint ownerCharacterId, string targetName, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(targetName);
        cancellationToken.ThrowIfCancellationRequested();
        var name = targetName.Trim();
        if (!CharacterNames.IsValid(name))
        {
            return new FriendChange(FriendOutcome.NotFound);
        }

        await using var connection = await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = Command(connection, transaction, IdByNameSql, CharacterNames.KeyOf(name));
        var targetId = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return targetId is long id
            ? await ChangeAsync(connection, transaction, ownerCharacterId, checked((uint)id), FriendOutcome.NotFound,
                static pair => pair.Request(), cancellationToken).ConfigureAwait(false)
            : new FriendChange(FriendOutcome.NotFound);
    }

    /// <inheritdoc/>
    public ValueTask<FriendChange> AdmitAsync(
        uint ownerCharacterId, uint requesterCharacterId, string requesterName, bool accept, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(requesterName);
        return ChangeByIdAsync(ownerCharacterId, requesterCharacterId,
            pair => pair.Admit(requesterName.Trim(), accept), cancellationToken);
    }

    /// <inheritdoc/>
    public ValueTask<FriendChange> DeleteAsync(
        uint ownerCharacterId, uint targetCharacterId, uint recordId, CancellationToken cancellationToken) =>
        ChangeByIdAsync(ownerCharacterId, targetCharacterId, pair => pair.Delete(recordId), cancellationToken);

    /// <inheritdoc/>
    public ValueTask<FriendChange> SetBlockedAsync(
        uint ownerCharacterId, uint targetCharacterId, uint recordId, bool blocked, CancellationToken cancellationToken) =>
        ChangeByIdAsync(ownerCharacterId, targetCharacterId, pair => pair.SetBlocked(recordId, blocked), cancellationToken);

    private async ValueTask<FriendChange> ChangeByIdAsync(
        uint ownerId, uint otherId, Func<FriendPair, FriendChange> decide, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        return await ChangeAsync(connection, transaction, ownerId, otherId, FriendOutcome.Invalid, decide, cancellationToken)
            .ConfigureAwait(false);
    }

    private static async ValueTask<FriendChange> ChangeAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, uint ownerId, uint otherId,
        FriendOutcome missing, Func<FriendPair, FriendChange> decide, CancellationToken cancellationToken)
    {
        var characters = await LockCharactersAsync(connection, transaction, ownerId, otherId, cancellationToken).ConfigureAwait(false);
        if (!characters.TryGetValue(ownerId, out var owner) || !characters.TryGetValue(otherId, out var other))
        {
            return new FriendChange(missing);
        }

        var pair = await ReadPairAsync(connection, transaction, owner, other, cancellationToken).ConfigureAwait(false);
        var change = decide(pair);
        switch (change.Outcome)
        {
            case FriendOutcome.Requested:
                change = await InsertPairAsync(connection, transaction, ownerId, otherId, change, cancellationToken).ConfigureAwait(false);
                break;

            case FriendOutcome.Confirmed:
                await ExecuteAsync(connection, transaction, ConfirmPairSql, cancellationToken,
                    (long)change.Owner!.RecordId, (long)change.Other!.RecordId, (short)FriendRelationship.Confirmed).ConfigureAwait(false);
                break;

            case FriendOutcome.Rejected or FriendOutcome.Deleted:
                await ExecuteAsync(connection, transaction, DeletePairSql, cancellationToken, (long)ownerId, (long)otherId)
                    .ConfigureAwait(false);
                break;

            case FriendOutcome.BlockChanged:
                await ExecuteAsync(connection, transaction, UpdateBlockSql, cancellationToken,
                    (long)change.Owner!.RecordId, (short)change.Owner.Relationship).ConfigureAwait(false);
                break;

            default:
                return change;
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return change;
    }

    private static async ValueTask<Dictionary<uint, FriendCharacter>> LockCharactersAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, uint ownerId, uint otherId, CancellationToken cancellationToken)
    {
        await using var command = Command(connection, transaction, LockCharactersSql, (long)ownerId, (long)otherId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var characters = new Dictionary<uint, FriendCharacter>(2);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var id = reader.Unsigned(0);
            characters.Add(id, new FriendCharacter(id, reader.GetString(1), reader.UnsignedShort(2)));
        }

        return characters;
    }

    private static async ValueTask<FriendPair> ReadPairAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, FriendCharacter owner, FriendCharacter other,
        CancellationToken cancellationToken)
    {
        FriendRecord? ownerRecord = null;
        FriendRecord? otherRecord = null;
        await using (var command = Command(connection, transaction, ReadPairSql, (long)owner.Id, (long)other.Id))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var recordId = reader.Unsigned(1);
                var relationship = (FriendRelationship)reader.GetInt16(2);
                if (reader.Unsigned(0) == owner.Id)
                {
                    ownerRecord = other.Row(recordId, relationship);
                }
                else
                {
                    otherRecord = owner.Row(recordId, relationship);
                }
            }
        }

        await using var counts = Command(connection, transaction, ReadCountsSql, (long)owner.Id, (long)other.Id);
        await using var totals = await counts.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await totals.ReadAsync(cancellationToken).ConfigureAwait(false);
        return new FriendPair(owner, other, ownerRecord, otherRecord,
            checked((int)totals.GetInt64(0)), checked((int)totals.GetInt64(1)));
    }

    private static async ValueTask<FriendChange> InsertPairAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, uint ownerId, uint otherId, FriendChange change,
        CancellationToken cancellationToken)
    {
        var ownerRecord = change.Owner!;
        var otherRecord = change.Other!;
        await using var command = Command(connection, transaction, InsertPairSql, (long)ownerId, (long)otherId,
            (short)ownerRecord.Relationship, (short)otherRecord.Relationship);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (reader.Unsigned(0) == ownerId)
            {
                ownerRecord = ownerRecord with { RecordId = reader.Unsigned(1) };
            }
            else
            {
                otherRecord = otherRecord with { RecordId = reader.Unsigned(1) };
            }
        }

        return change with { Owner = ownerRecord, Other = otherRecord };
    }

    private static async Task ExecuteAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, string sql, CancellationToken cancellationToken, params object[] parameters)
    {
        await using var command = Command(connection, transaction, sql, parameters);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static NpgsqlCommand Command(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql, params object[] parameters)
    {
        var command = new NpgsqlCommand(sql, connection, transaction);
        foreach (var parameter in parameters)
        {
            command.With(parameter);
        }

        return command;
    }
}
