using Npgsql;
using OpenTaan.GameServer.Inventories;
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

    private const string ClaimQuestSql = "UPDATE character_quests SET state = 'claimed', ended_at = $3 WHERE character_id = $1 AND quest_id = $2";

    private const string RecordQuestClaimSql =
        "INSERT INTO character_quest_claims (account_id, character_id, quest_id, taken_at, doubled, experience, gold, claimed_at) " +
        "VALUES ($1, $2, $3, $4, $5, $6, $7, $8) RETURNING claim_id";

    private const string RecordQuestItemSql =
        "INSERT INTO character_quest_claim_items (claim_id, line, item_id, quantity, expires_at) VALUES ($1, $2, $3, $4, $5)";

    private const string ForgetGoalsSql = "DELETE FROM character_quest_goals WHERE character_id = $1 AND quest_id = ANY ($2)";

    private const string KeepGoalsSql =
        "INSERT INTO character_quest_goals (character_id, quest_id, goal, count) " +
        "SELECT $1, quest_id, goal, count FROM unnest($2::bigint[], $3::smallint[], $4::integer[]) AS changed (quest_id, goal, count) " +
        "ON CONFLICT (character_id, quest_id, goal) DO UPDATE SET count = EXCLUDED.count";

    public async ValueTask<CharacterQuests?> GiveDueAsync(uint characterId, QuestCatalog catalog, ClientClock clock, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (await LockBuyerAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false) is not { } character)
        {
            return null;
        }

        var quests = await GiveDueLockedAsync(connection, transaction, characterId, character.Level, catalog, clock, now, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return quests;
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

    public async ValueTask<QuestClaim> ClaimAsync(uint characterId, QuestReceipt claim, QuestCatalog catalog, ClientClock clock, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(claim);

        var questId = claim.Quest.Id;
        await using var connection = await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (await LockBuyerAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false) is not { } owner
            || (await ReadQuestsLockedAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false))
                .Find(quest => quest.QuestId == questId) is not { State: QuestState.Active } quest)
        {
            return QuestClaim.Refused(QuestClaimOutcome.NoSuchQuest);
        }

        if (!QuestRules.IsDone(claim.Quest, quest, owner.Level))
        {
            return QuestClaim.Refused(QuestClaimOutcome.NotDone);
        }

        if (await GiveLockedAsync(connection, transaction, characterId, claim.Grants, now, cancellationToken).ConfigureAwait(false) is not { } placement)
        {
            return QuestClaim.Refused(QuestClaimOutcome.InventoryFull);
        }

        // The row is locked, so it is there.
        var before = (await ProgressAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false))!.Value;
        var pay = QuestRules.PayOf(claim.Rewards, claim.Doubled, owner.Level);
        var progress = before.WithExperience(pay.Experience).WithGold(pay.Gold);
        await UpdateProgressAsync(connection, transaction, characterId, progress, cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(connection, transaction, ClaimQuestSql, cancellationToken, (long)characterId, (long)questId, now.ToUniversalTime()).ConfigureAwait(false);

        var claimId = (long)(await ScalarAsync(connection, transaction, RecordQuestClaimSql, cancellationToken,
            (long)owner.AccountId, (long)characterId, (long)questId, quest.TakenAt.ToUniversalTime(), claim.Doubled,
            (long)pay.Experience, (long)pay.Gold, now.ToUniversalTime()).ConfigureAwait(false))!;
        for (var line = 0; line < claim.Grants.Count; line++)
        {
            var item = claim.Grants[line];
            await ExecuteAsync(connection, transaction, RecordQuestItemSql, cancellationToken,
                claimId, (short)line, (long)item.ItemId, (int)item.Quantity,
                InventoryRules.ExpiryOf(item, now) is { } expires ? (object)expires : DBNull.Value).ConfigureAwait(false);
        }

        var quests = await GiveDueLockedAsync(connection, transaction, characterId, progress.Level, catalog, clock, now, cancellationToken).ConfigureAwait(false);
        var items = await ReadLockedAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new QuestClaim(QuestClaimOutcome.Claimed, owner.Level, progress, quests, items, placement.Changed);
    }

    public async ValueTask<QuestGains?> CountAsync(uint characterId, uint questId, byte goal, QuestCatalog catalog, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (await LockBuyerAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false) is not { } character
            || QuestRules.DoneOnce(catalog, await ReadQuestsLockedAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false),
                questId, goal) is not { } change)
        {
            return null;
        }

        await KeepGoalsAsync(connection, transaction, characterId, [change], cancellationToken).ConfigureAwait(false);
        var quests = await ReadQuestsLockedAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new QuestGains(new CharacterQuests(character.Level, quests), character.Level, [change]);
    }

    private static Task KeepGoalsAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, uint characterId,
        IReadOnlyList<GoalChange> changed, CancellationToken cancellationToken) =>
        ExecuteAsync(connection, transaction, KeepGoalsSql, cancellationToken, (long)characterId,
            changed.Select(change => (long)change.QuestId).ToArray(),
            changed.Select(change => (short)change.Goal).ToArray(),
            changed.Select(change => (int)change.Count).ToArray());

    private static async Task<QuestGains> KeepQuestGainsLockedAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        QuestPayment payment, CancellationToken cancellationToken)
    {
        var id = payment.CharacterId;
        var quests = await ReadQuestsLockedAsync(connection, transaction, id, cancellationToken).ConfigureAwait(false);
        if (payment.LevelBefore is not { } before)
        {
            return QuestGains.Retry(payment.Level, quests);
        }

        var changed = payment.ChangesTo(quests);
        if (changed.Count > 0)
        {
            await KeepGoalsAsync(connection, transaction, id, changed, cancellationToken).ConfigureAwait(false);
        }

        var after = await GiveDueLockedAsync(connection, transaction, id, payment.Level, payment.Book.Catalog, payment.Book.Clock,
            payment.Ended, cancellationToken).ConfigureAwait(false);
        return new QuestGains(after, before, changed);
    }

    // Gives a character whose row the transaction has locked what is due to it, and returns all it has.
    private static async Task<CharacterQuests> GiveDueLockedAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, uint characterId, ushort level,
        QuestCatalog catalog, ClientClock clock, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var quests = await ReadQuestsLockedAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false);
        var given = QuestRules.Due(catalog, level, quests, clock, now);
        if (given.Count > 0)
        {
            var ids = given.Select(quest => (long)quest.QuestId).ToArray();
            await ExecuteAsync(connection, transaction, ForgetGoalsSql, cancellationToken, (long)characterId, ids).ConfigureAwait(false);
            await ExecuteAsync(connection, transaction, GiveQuestsSql, cancellationToken, (long)characterId, ids, now.ToUniversalTime()).ConfigureAwait(false);
            quests = await ReadQuestsLockedAsync(connection, transaction, characterId, cancellationToken).ConfigureAwait(false);
        }

        // As they were read back: the database keeps a moment less finely than the clock.
        return new CharacterQuests(level, quests) { Given = [.. given.Select(quest => quests.Find(kept => kept.QuestId == quest.QuestId)!)] };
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
