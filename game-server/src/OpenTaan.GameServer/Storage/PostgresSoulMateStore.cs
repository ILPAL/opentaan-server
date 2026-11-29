using Npgsql;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.SoulMates;

namespace OpenTaan.GameServer.Storage;

/// <summary>Soul mates, pending invitations and bonus settings kept in PostgreSQL.</summary>
public sealed class PostgresSoulMateStore(NpgsqlDataSource database, ICharacterStore characters, TimeProvider? time = null) : ISoulMateStore
{
    private const string ListSql = """
        SELECT c.account_id, c.character_id, m.started_at, m.total_points,
               CASE WHEN m.weekly_points_week = $2 THEN m.weekly_points ELSE 0 END, m.preview_stage_type
        FROM character_soul_mates m
        JOIN characters c ON c.character_id = CASE WHEN m.first_character_id = $1
            THEN m.second_character_id ELSE m.first_character_id END
        WHERE m.first_character_id = $1 OR m.second_character_id = $1
        ORDER BY m.started_at, c.character_id
        """;

    private const string IdByNameSql = "SELECT character_id FROM characters WHERE name_key = $1";

    // Every write takes the participating character locks in id order. This protects the
    // independent caps on both lists and uses the same order as friend changes and payouts.
    private const string LockPeersSql = """
        SELECT character_id, name FROM characters WHERE character_id IN ($1, $2)
        ORDER BY character_id FOR NO KEY UPDATE
        """;

    private const string ReadPairSql = """
        SELECT EXISTS (SELECT 1 FROM character_soul_mates
                       WHERE first_character_id = LEAST($1, $2) AND second_character_id = GREATEST($1, $2)),
               (SELECT count(*) FROM character_soul_mates WHERE first_character_id = $1 OR second_character_id = $1),
               (SELECT count(*) FROM character_soul_mates WHERE first_character_id = $2 OR second_character_id = $2),
               (SELECT expires_at FROM character_soul_mate_invitations
                WHERE requester_character_id = $1 AND target_character_id = $2)
        """;

    private const string RemoveExpiredInvitationsSql = """
        DELETE FROM character_soul_mate_invitations WHERE requester_character_id = $1 AND expires_at <= $2
        """;

    private const string InsertInvitationSql = """
        INSERT INTO character_soul_mate_invitations (requester_character_id, target_character_id, expires_at)
        VALUES ($1, $2, $3)
        """;

    private const string RemoveInvitationSql = """
        DELETE FROM character_soul_mate_invitations WHERE requester_character_id = $1 AND target_character_id = $2
        """;

    private const string RemoveBothInvitationsSql = """
        DELETE FROM character_soul_mate_invitations WHERE (requester_character_id, target_character_id) IN (($1, $2), ($2, $1))
        """;

    private const string InsertRelationshipSql = """
        INSERT INTO character_soul_mates (first_character_id, second_character_id, started_at)
        VALUES (LEAST($1, $2), GREATEST($1, $2), $3)
        """;

    private const string DeleteRelationshipSql = """
        DELETE FROM character_soul_mates WHERE first_character_id = LEAST($1, $2) AND second_character_id = GREATEST($1, $2)
        """;

    private const string ReadBonusSql = """
        SELECT experience, gold FROM character_soul_mate_bonuses WHERE character_id = $1 AND slot = $2
        """;

    private const string KeepBonusSql = """
        INSERT INTO character_soul_mate_bonuses (character_id, slot, experience, gold)
        SELECT character_id, $2, $3, $4 FROM characters WHERE character_id = $1 FOR KEY SHARE
        ON CONFLICT (character_id, slot) DO UPDATE SET experience = excluded.experience, gold = excluded.gold
        """;

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public async ValueTask<IReadOnlyList<SoulMateRecord>> ListAsync(uint characterId, CancellationToken cancellationToken)
    {
        var kept = new List<Relationship>();
        var week = SoulMatePointWeek.StartingAt(_time.GetUtcNow());
        await using (var command = database.CreateCommand(ListSql).With((long)characterId).With(week))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                kept.Add(new Relationship(reader.Unsigned(0), reader.Unsigned(1), reader.GetFieldValue<DateTimeOffset>(2),
                    reader.Unsigned(3), reader.Unsigned(4), reader.GetString(5)));
            }
        }

        var records = new List<SoulMateRecord>(kept.Count);
        foreach (var mate in kept)
        {
            var owned = await characters.FindByAccountAsync(mate.AccountId, cancellationToken).ConfigureAwait(false);
            if (owned.FirstOrDefault(character => character.CharacterId == mate.CharacterId) is { } character)
            {
                records.Add(new SoulMateRecord(character.CharacterId, character.Name, character.Info.Level, character.Appearance,
                    mate.StartedAt, mate.TotalPoints, mate.WeeklyPoints, mate.PreviewStageType));
            }
        }

        return records;
    }

    public async ValueTask<SoulMateChange> InviteAsync(
        uint requesterId, string targetName, Func<uint, bool> isOnline, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(targetName);
        ArgumentNullException.ThrowIfNull(isOnline);
        await using var connection = await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var name = targetName.Trim();
        var targetId = CharacterNames.IsValid(name)
            ? await FindIdAsync(connection, transaction, name, cancellationToken).ConfigureAwait(false)
            : 0;
        var peers = await LockPeersAsync(connection, transaction, requesterId, targetId, cancellationToken).ConfigureAwait(false);
        if (!peers.TryGetValue(requesterId, out var requester))
        {
            return new SoulMateChange(SoulMateOutcome.Invalid);
        }

        if (!peers.TryGetValue(targetId, out var target))
        {
            return new SoulMateChange(SoulMateOutcome.Missing, requester);
        }

        var pair = await ReadPairAsync(connection, transaction, requester, target, cancellationToken).ConfigureAwait(false);
        var now = _time.GetUtcNow();
        var result = pair.Invite(now, isOnline);
        if (result.Outcome == SoulMateOutcome.Invited)
        {
            await ExecuteAsync(connection, transaction, RemoveExpiredInvitationsSql, cancellationToken, (long)requesterId, now)
                .ConfigureAwait(false);
            await ExecuteAsync(connection, transaction, InsertInvitationSql, cancellationToken,
                (long)requesterId, (long)targetId, now + SoulMatePair.InvitationLifetime).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    public async ValueTask<SoulMateChange> AnswerAsync(
        uint targetId, uint requesterId, bool accept, Func<uint, bool> isOnline, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(isOnline);
        await using var connection = await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var peers = await LockPeersAsync(connection, transaction, requesterId, targetId, cancellationToken).ConfigureAwait(false);
        if (!peers.TryGetValue(requesterId, out var requester) || !peers.TryGetValue(targetId, out var target))
        {
            return new SoulMateChange(SoulMateOutcome.Missing);
        }

        var pair = await ReadPairAsync(connection, transaction, requester, target, cancellationToken).ConfigureAwait(false);
        var now = _time.GetUtcNow();
        var result = pair.Answer(now, accept, isOnline);
        if (pair.InvitationExpiresAt is not null)
        {
            // A successful answer satisfies any crossed invitation as well, so a delayed
            // answer cannot recreate the same relationship after a subsequent deletion.
            var remove = result.Outcome == SoulMateOutcome.Accepted ? RemoveBothInvitationsSql : RemoveInvitationSql;
            await ExecuteAsync(connection, transaction, remove, cancellationToken, (long)requesterId, (long)targetId)
                .ConfigureAwait(false);
            if (result.Outcome == SoulMateOutcome.Accepted)
            {
                await ExecuteAsync(connection, transaction, InsertRelationshipSql, cancellationToken, (long)requesterId, (long)targetId, now)
                    .ConfigureAwait(false);
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    public async ValueTask<SoulMateChange> DeleteAsync(uint characterId, uint mateId, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var peers = await LockPeersAsync(connection, transaction, characterId, mateId, cancellationToken).ConfigureAwait(false);
        if (!peers.TryGetValue(characterId, out var requester) || !peers.TryGetValue(mateId, out var mate))
        {
            return new SoulMateChange(SoulMateOutcome.Missing);
        }

        var deleted = await ExecuteAsync(connection, transaction, DeleteRelationshipSql, cancellationToken, (long)characterId, (long)mateId)
            .ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new SoulMateChange(deleted > 0 ? SoulMateOutcome.Deleted : SoulMateOutcome.Missing, requester, mate);
    }

    public async ValueTask<SoulMateBonus> BonusAsync(uint characterId, byte slot, CancellationToken cancellationToken)
    {
        await using var command = database.CreateCommand(ReadBonusSql).With((long)characterId).With((short)slot);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new SoulMateBonus(reader.GetBoolean(0), reader.GetBoolean(1)) : default;
    }

    public async ValueTask<bool> SetBonusAsync(uint characterId, byte slot, SoulMateBonus bonus, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (slot > 1)
        {
            return false;
        }

        await using var command = database.CreateCommand(KeepBonusSql)
            .With((long)characterId).With((short)slot).With(bonus.Experience).With(bonus.Gold);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0;
    }

    private static async Task<uint> FindIdAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, string name, CancellationToken cancellationToken)
    {
        await using var command = Command(connection, transaction, IdByNameSql, CharacterNames.KeyOf(name));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long id ? checked((uint)id) : 0;
    }

    private static async Task<Dictionary<uint, SoulMatePeer>> LockPeersAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, uint first, uint second, CancellationToken cancellationToken)
    {
        await using var command = Command(connection, transaction, LockPeersSql, (long)first, (long)second);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var peers = new Dictionary<uint, SoulMatePeer>(2);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var id = reader.Unsigned(0);
            peers.Add(id, new SoulMatePeer(id, reader.GetString(1)));
        }

        return peers;
    }

    private static async Task<SoulMatePair> ReadPairAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, SoulMatePeer requester, SoulMatePeer target,
        CancellationToken cancellationToken)
    {
        await using var command = Command(connection, transaction, ReadPairSql, (long)requester.CharacterId, (long)target.CharacterId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        return new SoulMatePair(requester, target, reader.GetBoolean(0), checked((int)reader.GetInt64(1)),
            checked((int)reader.GetInt64(2)), reader.IsDBNull(3) ? null : reader.GetFieldValue<DateTimeOffset>(3));
    }

    private static async Task<int> ExecuteAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, string sql, CancellationToken cancellationToken, params object[] parameters)
    {
        await using var command = Command(connection, transaction, sql, parameters);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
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

    private sealed record Relationship(
        uint AccountId, uint CharacterId, DateTimeOffset StartedAt, uint TotalPoints, uint WeeklyPoints, string PreviewStageType);
}
