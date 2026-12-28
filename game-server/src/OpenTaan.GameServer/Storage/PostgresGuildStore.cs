using Microsoft.Extensions.Options;
using Npgsql;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Guilds;

namespace OpenTaan.GameServer.Storage;

/// <summary>Guilds, their members and when a character last left one, kept in PostgreSQL.</summary>
/// <remarks>
/// <para>
/// Every change holds its guild's row from before it reads the guild until it is committed,
/// so changes to one guild are made one after another, each checked against what the one
/// before left.
/// </para>
/// <para>
/// A change that needs a character's row as well, to found, join or leave, takes that row
/// first and the guild's second. Whatever else takes both must do the same, as a match does
/// that adds points to guilds, or two of them could each wait for the other.
/// </para>
/// </remarks>
public sealed class PostgresGuildStore(NpgsqlDataSource database, IOptions<GuildOptions> options, TimeProvider? time = null) : IGuildStore
{
    private const string LockCharacterSql = "SELECT level, gold FROM characters WHERE character_id = $1 FOR NO KEY UPDATE";

    private const string GuildIdSql = "SELECT guild_id FROM guild_members WHERE character_id = $1";

    private const string LockGuildSql = "SELECT 1 FROM guilds WHERE guild_id = $1 FOR NO KEY UPDATE";

    // Ids grow, so of two guilds the one with the lower is the older.
    private const string ReadSql = """
        SELECT g.name, g.notice, g.points, m.character_id, c.name, c.level,
               m.character_id = g.master_character_id, m.is_officer, m.joined_at,
               1 + (SELECT count(*) FROM guilds o WHERE o.points > g.points OR (o.points = g.points AND o.guild_id < g.guild_id))
        FROM guilds g
        JOIN guild_members m USING (guild_id)
        JOIN characters c ON c.character_id = m.character_id
        WHERE g.guild_id = $1
        ORDER BY m.joined_at, m.character_id
        """;

    private const string StandingsSql = """
        SELECT guild_id, place, points
        FROM (SELECT guild_id, points, rank() OVER (ORDER BY points DESC, guild_id) AS place FROM guilds) AS standings
        WHERE guild_id = ANY($1)
        """;

    private const string LeftAtSql = "SELECT left_at FROM guild_departures WHERE character_id = $1";

    // Another guild founded at once under the name is waited for, and then has it.
    private const string InsertGuildSql = """
        INSERT INTO guilds (name, name_key, master_character_id, founded_at) VALUES ($1, $2, $3, $4)
        ON CONFLICT (name_key) DO NOTHING RETURNING guild_id
        """;

    private const string InsertMemberSql = "INSERT INTO guild_members (character_id, guild_id, joined_at) VALUES ($1, $2, $3)";

    private const string SpendGoldSql = "UPDATE characters SET gold = gold - $2 WHERE character_id = $1";

    private const string DeleteMemberSql = "DELETE FROM guild_members WHERE character_id = $1";

    private const string DeleteGuildSql = "DELETE FROM guilds WHERE guild_id = $1";

    private const string UpdateMemberSql = "UPDATE guild_members SET is_officer = $2 WHERE character_id = $1";

    private const string UpdateGuildSql = "UPDATE guilds SET notice = $2, master_character_id = $3 WHERE guild_id = $1";

    private const string KeepDepartureSql = """
        INSERT INTO guild_departures (character_id, left_at) VALUES ($1, $2)
        ON CONFLICT (character_id) DO UPDATE SET left_at = excluded.left_at
        """;

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public async ValueTask<Guild?> FindByMemberAsync(uint characterId, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await GuildIdAsync(connection, null, characterId, cancellationToken).ConfigureAwait(false) is { } guildId
            ? await ReadAsync(connection, null, guildId, cancellationToken).ConfigureAwait(false)
            : null;
    }

    public async ValueTask<IReadOnlyDictionary<uint, GuildStanding>> StandingsAsync(
        IReadOnlyCollection<uint> guildIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(guildIds);
        await using var connection = await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = Command(connection, null, StandingsSql, guildIds.Select(guildId => (long)guildId).ToArray());
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var standings = new Dictionary<uint, GuildStanding>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            standings.Add(reader.Unsigned(0), new GuildStanding(reader.Unsigned(1), reader.Unsigned(2)));
        }

        return standings;
    }

    public async ValueTask<GuildFounding> FoundAsync(uint characterId, string name, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!GuildNames.IsValid(name))
        {
            return new GuildFounding(GuildOutcome.InvalidName);
        }

        await using var connection = await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (await LockCharacterAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false) is not { } founder)
        {
            return new GuildFounding(GuildOutcome.NoSuchCharacter);
        }

        var inGuild = await GuildIdAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false) is not null;
        if (GuildEntry.FoundingProblem(options.Value, inGuild, founder.Level, founder.Gold) is { } problem)
        {
            return new GuildFounding(problem);
        }

        var now = _time.GetUtcNow();
        if (await ScalarAsync(connection, transaction, InsertGuildSql, cancellationToken,
                name, CharacterNames.KeyOf(name), (long)characterId, now).ConfigureAwait(false) is not long guildId)
        {
            return new GuildFounding(GuildOutcome.NameTaken);
        }

        var cost = options.Value.FoundingCost;
        await ExecuteAsync(connection, transaction, InsertMemberSql, cancellationToken, (long)characterId, guildId, now).ConfigureAwait(false);
        await ExecuteAsync(connection, transaction, SpendGoldSql, cancellationToken, (long)characterId, (long)cost).ConfigureAwait(false);
        var guild = await ReadAsync(connection, transaction, checked((uint)guildId), cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new GuildFounding(GuildOutcome.Done, guild, founder.Gold - cost);
    }

    public async ValueTask<GuildChange> JoinAsync(uint guildId, uint characterId, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (await LockCharacterAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false) is null)
        {
            return new GuildChange(GuildOutcome.NoSuchCharacter);
        }

        if (await LockGuildAsync(connection, transaction, guildId, cancellationToken).ConfigureAwait(false) is not { } guild)
        {
            return new GuildChange(GuildOutcome.NoSuchGuild);
        }

        var now = _time.GetUtcNow();
        var inGuild = await GuildIdAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false) is not null;
        var leftAt = await LeftAtAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false);
        if (GuildEntry.JoiningProblem(options.Value, inGuild, leftAt, now, guild.Members.Count) is { } problem)
        {
            return new GuildChange(problem);
        }

        await ExecuteAsync(connection, transaction, InsertMemberSql, cancellationToken, (long)characterId, (long)guildId, now).ConfigureAwait(false);
        var joined = await ReadAsync(connection, transaction, guildId, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new GuildChange(GuildOutcome.Done, joined);
    }

    public async ValueTask<GuildChange> LeaveAsync(uint characterId, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (await LockCharacterAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false) is null)
        {
            return new GuildChange(GuildOutcome.NotInGuild);
        }

        var change = await ChangeAsync(connection, transaction, characterId, guild => guild.Leave(characterId), cancellationToken).ConfigureAwait(false);
        if (change.Outcome is GuildOutcome.Done or GuildOutcome.Closed)
        {
            await ExecuteAsync(connection, transaction, KeepDepartureSql, cancellationToken, (long)characterId, _time.GetUtcNow()).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        return change;
    }

    public ValueTask<GuildChange> ExpelAsync(uint actorId, uint targetId, CancellationToken cancellationToken) =>
        ChangeAsync(actorId, guild => guild.Expel(actorId, targetId), cancellationToken);

    public ValueTask<GuildChange> ChangeGradeAsync(uint actorId, uint targetId, bool promote, CancellationToken cancellationToken) =>
        ChangeAsync(actorId, guild => guild.ChangeGrade(actorId, targetId, promote), cancellationToken);

    public ValueTask<GuildChange> HandOverAsync(uint actorId, uint targetId, CancellationToken cancellationToken) =>
        ChangeAsync(actorId, guild => guild.HandOver(actorId, targetId), cancellationToken);

    public ValueTask<GuildChange> SetNoticeAsync(uint actorId, string notice, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notice);
        return ChangeAsync(actorId, guild => guild.SetNotice(actorId, notice), cancellationToken);
    }

    private async ValueTask<GuildChange> ChangeAsync(uint actorId, Func<Guild, GuildChange> change, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var result = await ChangeAsync(connection, transaction, actorId, change, cancellationToken).ConfigureAwait(false);
        if (result.Outcome == GuildOutcome.Done)
        {
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    // Holds the actor's guild and writes what change makes of it, leaving the commit to the
    // caller. An actor who left that guild before it was held is no longer in it, which the
    // change itself finds.
    private static async ValueTask<GuildChange> ChangeAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, uint actorId, Func<Guild, GuildChange> change, CancellationToken cancellationToken)
    {
        if (await GuildIdAsync(connection, transaction, actorId, cancellationToken).ConfigureAwait(false) is not { } guildId
            || await LockGuildAsync(connection, transaction, guildId, cancellationToken).ConfigureAwait(false) is not { } before)
        {
            return new GuildChange(GuildOutcome.NotInGuild);
        }

        var result = change(before);
        if (result.Outcome == GuildOutcome.Closed || result.Guild is not null)
        {
            await WriteAsync(connection, transaction, before, result.Guild, cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    // Writes only what differs between a guild before a change and after it, or its end.
    private static async Task WriteAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guild before, Guild? after, CancellationToken cancellationToken)
    {
        foreach (var member in before.Members)
        {
            var left = after?.Find(member.CharacterId);
            if (left is null)
            {
                await ExecuteAsync(connection, transaction, DeleteMemberSql, cancellationToken, (long)member.CharacterId).ConfigureAwait(false);
            }
            else if (left.Grade != member.Grade)
            {
                await ExecuteAsync(connection, transaction, UpdateMemberSql, cancellationToken,
                    (long)member.CharacterId, left.Grade == GuildGrade.Officer).ConfigureAwait(false);
            }
        }

        if (after is null)
        {
            await ExecuteAsync(connection, transaction, DeleteGuildSql, cancellationToken, (long)before.GuildId).ConfigureAwait(false);
        }
        else if (after.Notice != before.Notice || after.Master.CharacterId != before.Master.CharacterId)
        {
            await ExecuteAsync(connection, transaction, UpdateGuildSql, cancellationToken,
                (long)after.GuildId, after.Notice, (long)after.Master.CharacterId).ConfigureAwait(false);
        }
    }

    private static async Task<(ushort Level, uint Gold)?> LockCharacterAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, uint characterId, CancellationToken cancellationToken)
    {
        await using var command = Command(connection, transaction, LockCharacterSql, (long)characterId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? (reader.UnsignedShort(0), reader.Unsigned(1)) : null;
    }

    // Read by a statement of its own once the row is held, so it sees what the last holder committed.
    private static async Task<Guild?> LockGuildAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, uint guildId, CancellationToken cancellationToken) =>
        await ScalarAsync(connection, transaction, LockGuildSql, cancellationToken, (long)guildId).ConfigureAwait(false) is null
            ? null
            : await ReadAsync(connection, transaction, guildId, cancellationToken).ConfigureAwait(false);

    private static async Task<Guild?> ReadAsync(
        NpgsqlConnection connection, NpgsqlTransaction? transaction, uint guildId, CancellationToken cancellationToken)
    {
        await using var command = Command(connection, transaction, ReadSql, (long)guildId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        Guild? guild = null;
        var members = new List<GuildMemberRecord>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            guild ??= new Guild(guildId, reader.GetString(0), reader.GetString(1), reader.Unsigned(2), reader.Unsigned(9), members);
            var grade = reader.GetBoolean(6) ? GuildGrade.Master : reader.GetBoolean(7) ? GuildGrade.Officer : GuildGrade.Member;
            members.Add(new GuildMemberRecord(reader.Unsigned(3), reader.GetString(4), reader.UnsignedShort(5), grade,
                reader.GetFieldValue<DateTimeOffset>(8)));
        }

        return guild;
    }

    private static async Task<uint?> GuildIdAsync(
        NpgsqlConnection connection, NpgsqlTransaction? transaction, uint characterId, CancellationToken cancellationToken) =>
        await ScalarAsync(connection, transaction, GuildIdSql, cancellationToken, (long)characterId).ConfigureAwait(false) is long guildId
            ? checked((uint)guildId)
            : null;

    private static async Task<DateTimeOffset?> LeftAtAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, uint characterId, CancellationToken cancellationToken)
    {
        await using var command = Command(connection, transaction, LeftAtSql, (long)characterId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? reader.GetFieldValue<DateTimeOffset>(0) : null;
    }

    private static async Task<object?> ScalarAsync(
        NpgsqlConnection connection, NpgsqlTransaction? transaction, string sql, CancellationToken cancellationToken, params object[] parameters)
    {
        await using var command = Command(connection, transaction, sql, parameters);
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task ExecuteAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, string sql, CancellationToken cancellationToken, params object[] parameters)
    {
        await using var command = Command(connection, transaction, sql, parameters);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static NpgsqlCommand Command(NpgsqlConnection connection, NpgsqlTransaction? transaction, string sql, params object[] parameters)
    {
        var command = new NpgsqlCommand(sql, connection, transaction);
        foreach (var parameter in parameters)
        {
            command.With(parameter);
        }

        return command;
    }
}
