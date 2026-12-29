using Npgsql;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Rankings;
using OpenTaan.Protocol.Rankings;

namespace OpenTaan.GameServer.Storage;

/// <summary>The ranking of characters, kept in PostgreSQL.</summary>
/// <remarks>
/// An update holds its own record from its first statement until it is committed, so two at once
/// are made one after the other, and the second finds itself done. It then holds every
/// character's row, by id, as a match does that pays several, and only after them the ranking's
/// rows, as a deletion does, so none of these can each wait for another.
/// </remarks>
public sealed class PostgresRankingStore(NpgsqlDataSource database, TimeProvider? time = null) : IRankingStore
{
    // Changes no row when the ranking was updated at $2 or since.
    private const string BeginUpdateSql = """
        INSERT INTO ranking_updates (ranking, updated_at) VALUES ('characters', $1)
        ON CONFLICT (ranking) DO UPDATE SET updated_at = excluded.updated_at WHERE ranking_updates.updated_at < $2
        """;

    // A character deleted meanwhile is waited for, and then not there to be ranked. Ids grow,
    // so of two characters the one with the lower is the older.
    private const string RankSql = """
        INSERT INTO character_ranks (character_id, place, experience)
        SELECT character_id,
               row_number() OVER (ORDER BY level DESC, experience DESC, force_medals DESC, kill_medals DESC, support_medals DESC, character_id),
               experience
        FROM (SELECT character_id, level, experience, force_medals, kill_medals, support_medals
              FROM characters ORDER BY character_id FOR KEY SHARE) AS held
        ON CONFLICT (character_id) DO UPDATE
        SET previous_place = character_ranks.place, place = excluded.place, experience = excluded.experience
        """;

    // One statement, so the page, how many there are and its rows are of one moment. With no
    // rows on the page it still gives one, of nulls after the first two columns.
    private const string PageSql = """
        WITH shown AS (
            SELECT least($1, last) AS page, last + 1 AS pages
            FROM (SELECT (coalesce(max(place), 1)::bigint - 1) / $2 AS last FROM character_ranks) AS whole)
        SELECT s.page, s.pages, r.character_id, r.name, r.place, r.previous_place, r.experience
        FROM shown s
        LEFT JOIN (SELECT character_id, name, place, previous_place, k.experience FROM character_ranks k JOIN characters USING (character_id)) r
            ON r.place > s.page * $2 AND r.place <= (s.page + 1) * $2
        ORDER BY r.place
        """;

    private const string FindSql =
        "SELECT character_id, c.name, k.place, k.previous_place, k.experience FROM character_ranks k JOIN characters c USING (character_id) WHERE ";

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public async ValueTask<bool> UpdateAsync(DateTimeOffset due, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using var begin = new NpgsqlCommand(BeginUpdateSql, connection, transaction)
            .With(_time.GetUtcNow())
            .With(due.ToUniversalTime());
        if (await begin.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 0)
        {
            return false;
        }

        await using var rank = new NpgsqlCommand(RankSql, connection, transaction);
        await rank.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    public async ValueTask<RankingPage> PageAsync(uint page, CancellationToken cancellationToken)
    {
        await using var command = database.CreateCommand(PageSql).With((long)page).With((long)PrGetUserRanking.MostRows);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        (uint Page, uint Pages) shown = default;
        var rows = new List<RankedCharacter>(PrGetUserRanking.MostRows);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            shown = (reader.Unsigned(0), reader.Unsigned(1));
            if (!reader.IsDBNull(2))
            {
                rows.Add(Read(reader, from: 2));
            }
        }

        return new RankingPage(shown.Page, shown.Pages, rows);
    }

    public ValueTask<RankedCharacter?> FindAsync(uint characterId, CancellationToken cancellationToken) =>
        FindAsync("character_id = $1", (long)characterId, cancellationToken);

    public ValueTask<RankedCharacter?> FindByNameAsync(string name, CancellationToken cancellationToken) =>
        CharacterNames.IsValid(name)
            ? FindAsync("c.name_key = $1", CharacterNames.KeyOf(name), cancellationToken)
            : ValueTask.FromResult<RankedCharacter?>(null);

    public ValueTask<RankedCharacter?> FindByPlaceAsync(uint place, CancellationToken cancellationToken) =>
        FindAsync("k.place = $1", (long)place, cancellationToken);

    private async ValueTask<RankedCharacter?> FindAsync(string condition, object value, CancellationToken cancellationToken)
    {
        await using var command = database.CreateCommand(FindSql + condition).With(value);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? Read(reader, from: 0) : null;
    }

    private static RankedCharacter Read(NpgsqlDataReader reader, int from) => new(
        reader.Unsigned(from),
        reader.GetString(from + 1),
        reader.GetInt32(from + 2),
        reader.IsDBNull(from + 3) ? null : reader.GetInt32(from + 3),
        reader.Unsigned(from + 4));
}
