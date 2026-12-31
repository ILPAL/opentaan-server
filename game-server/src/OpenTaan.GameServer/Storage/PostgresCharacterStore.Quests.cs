using Npgsql;
using OpenTaan.GameServer.Quests;

namespace OpenTaan.GameServer.Storage;

// The quests each character was given. The host's file says what they are.
public sealed partial class PostgresCharacterStore : IQuestStore
{
    private const string QuestsSql =
        "SELECT quest_id, state, taken_at, ended_at, " +
        "ARRAY(SELECT goal FROM character_quest_goals AS done WHERE done.character_id = quest.character_id AND done.quest_id = quest.quest_id ORDER BY goal), " +
        "ARRAY(SELECT count FROM character_quest_goals AS done WHERE done.character_id = quest.character_id AND done.quest_id = quest.quest_id ORDER BY goal) " +
        "FROM character_quests AS quest WHERE character_id = $1 ORDER BY quest_id";

    // A quest had before is taken anew.
    private const string GiveQuestsSql =
        "INSERT INTO character_quests (character_id, quest_id, state, taken_at) " +
        "SELECT $1, quest_id, 'active', $3 FROM unnest($2::bigint[]) AS given (quest_id) " +
        "ON CONFLICT (character_id, quest_id) DO UPDATE SET state = 'active', taken_at = EXCLUDED.taken_at, ended_at = NULL";

    private const string DropQuestSql = "UPDATE character_quests SET state = 'dropped', ended_at = $3 WHERE character_id = $1 AND quest_id = $2";

    private const string ForgetGoalsSql = "DELETE FROM character_quest_goals WHERE character_id = $1 AND quest_id = ANY ($2)";

    public async ValueTask<CharacterQuests?> GiveDueAsync(uint characterId, QuestCatalog catalog, ClientClock clock, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (await LockBuyerAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false) is not { } character)
        {
            return null;
        }

        var quests = await ReadQuestsLockedAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false);
        var given = QuestRules.Due(catalog, character.Level, quests, clock, now).Select(quest => (long)quest.QuestId).ToArray();
        if (given.Length > 0)
        {
            await ExecuteAsync(connection, transaction, ForgetGoalsSql, cancellationToken, (long)characterId, given).ConfigureAwait(false);
            await ExecuteAsync(connection, transaction, GiveQuestsSql, cancellationToken, (long)characterId, given, now.ToUniversalTime()).ConfigureAwait(false);
            quests = await ReadQuestsLockedAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new CharacterQuests(character.Level, quests);
    }

    public async ValueTask<bool> DropAsync(uint characterId, uint questId, QuestCatalog catalog, ClientClock clock, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await ScalarAsync(connection, transaction, LockItemOwnerSql, cancellationToken, (long)characterId).ConfigureAwait(false);
        var quests = await ReadQuestsLockedAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false);
        if (!QuestRules.MayDrop(catalog, quests.Find(quest => quest.QuestId == questId), clock, now))
        {
            return false;
        }

        await ExecuteAsync(connection, transaction, ForgetGoalsSql, cancellationToken, (long)characterId, new[] { (long)questId }).ConfigureAwait(false);
        await ExecuteAsync(connection, transaction, DropQuestSql, cancellationToken, (long)characterId, (long)questId, now.ToUniversalTime()).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    // The quests of a character whose row the transaction has locked.
    private static async Task<List<StoredQuest>> ReadQuestsLockedAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        uint characterId, CancellationToken cancellationToken)
    {
        await using var command = Command(connection, transaction, QuestsSql, [(long)characterId]);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var quests = new List<StoredQuest>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var goals = reader.GetFieldValue<short[]>(4).Select(goal => checked((byte)goal));
            var counts = reader.GetFieldValue<int[]>(5).Select(count => checked((ushort)count));
            quests.Add(new StoredQuest(
                reader.Unsigned(0),
                StateOf(reader.GetString(1)),
                reader.GetFieldValue<DateTimeOffset>(2),
                reader.IsDBNull(3) ? null : reader.GetFieldValue<DateTimeOffset>(3),
                goals.Zip(counts).ToDictionary()));
        }

        return quests;
    }

    // As the schema names each state.
    private static QuestState StateOf(string name) => name switch
    {
        "active" => QuestState.Active,
        "claimed" => QuestState.Claimed,
        "dropped" => QuestState.Dropped,
        _ => throw new InvalidDataException($"A quest is {name}, which no migration allowed"),
    };
}
