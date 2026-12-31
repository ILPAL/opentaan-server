using OpenTaan.GameServer.Quests;

namespace OpenTaan.GameServer.Characters;

public sealed partial class InMemoryCharacterStore : IQuestStore
{
    // Each character's quests, by their ids and in their order.
    private readonly Dictionary<uint, SortedDictionary<uint, StoredQuest>> _quests = [];

    public ValueTask<CharacterQuests?> GiveDueAsync(uint characterId, QuestCatalog catalog, ClientClock clock, DateTimeOffset now, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            return ValueTask.FromResult(_characters.ContainsKey(characterId) ? GiveDueLocked(characterId, catalog, clock, now) : null);
        }
    }

    public ValueTask<bool> DropAsync(uint characterId, uint questId, QuestCatalog catalog, ClientClock clock, DateTimeOffset now, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            if (QuestOf(characterId, questId) is not { } quest || !QuestRules.MayDrop(catalog, quest, clock, now))
            {
                return ValueTask.FromResult(false);
            }

            _quests[characterId][questId] = StoredQuest.Given(questId, quest.TakenAt) with { State = QuestState.Dropped, EndedAt = now };
            return ValueTask.FromResult(true);
        }
    }

    // Memory keeps no record of claims, as it keeps none of purchases.
    public ValueTask<QuestClaim> ClaimAsync(uint characterId, QuestReceipt claim, QuestCatalog catalog, ClientClock clock, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(claim);

        lock (_lock)
        {
            if (QuestOf(characterId, claim.Quest.Id) is not { State: QuestState.Active } quest)
            {
                return ValueTask.FromResult(QuestClaim.Refused(QuestClaimOutcome.NoSuchQuest));
            }

            var character = _characters[characterId];
            var level = character.Info.Level;
            if (!QuestRules.IsDone(claim.Quest, quest, level))
            {
                return ValueTask.FromResult(QuestClaim.Refused(QuestClaimOutcome.NotDone));
            }

            if (GiveLocked(characterId, claim.Grants, now) is not { } placement)
            {
                return ValueTask.FromResult(QuestClaim.Refused(QuestClaimOutcome.InventoryFull));
            }

            var pay = QuestRules.PayOf(claim.Rewards, claim.Doubled, level);
            var progress = CharacterProgress.Of(character.Info).WithExperience(pay.Experience).WithGold(pay.Gold);
            _characters[characterId] = character.WithProgress(progress);
            _quests[characterId][quest.QuestId] = quest with { State = QuestState.Claimed, EndedAt = now };
            return ValueTask.FromResult(new QuestClaim(
                QuestClaimOutcome.Claimed, level, progress, GiveDueLocked(characterId, catalog, clock, now), ItemsOf(characterId), placement.Changed));
        }
    }

    public ValueTask<QuestGains?> CountAsync(uint characterId, uint questId, byte goal, QuestCatalog catalog, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            if (!_quests.TryGetValue(characterId, out var quests) || QuestRules.DoneOnce(catalog, quests.Values, questId, goal) is not { } change)
            {
                return ValueTask.FromResult<QuestGains?>(null);
            }

            KeepGoals(quests, [change]);
            var level = _characters[characterId].Info.Level;
            return ValueTask.FromResult<QuestGains?>(new QuestGains(new CharacterQuests(level, [.. quests.Values]), level, [change]));
        }
    }

    private StoredQuest? QuestOf(uint characterId, uint questId) => _quests.GetValueOrDefault(characterId)?.GetValueOrDefault(questId);

    private SortedDictionary<uint, StoredQuest> QuestsLocked(uint characterId)
    {
        if (!_quests.TryGetValue(characterId, out var quests))
        {
            _quests.Add(characterId, quests = []);
        }

        return quests;
    }

    private QuestGains KeepQuestGainsLocked(QuestPayment payment)
    {
        var id = payment.CharacterId;
        var quests = QuestsLocked(id);
        if (payment.LevelBefore is not { } before)
        {
            return QuestGains.Retry(payment.Level, [.. quests.Values]);
        }

        var changed = payment.ChangesTo(quests.Values);
        KeepGoals(quests, changed);
        return new QuestGains(GiveDueLocked(id, payment.Book.Catalog, payment.Book.Clock, payment.Ended), before, changed);
    }

    private static void KeepGoals(SortedDictionary<uint, StoredQuest> quests, IReadOnlyList<GoalChange> changed)
    {
        foreach (var goals in changed.GroupBy(change => change.QuestId))
        {
            // Earlier answers must still show the counts as they were then.
            var quest = quests[goals.Key];
            var counts = new Dictionary<byte, ushort>(quest.Counts);
            foreach (var change in goals)
            {
                counts[change.Goal] = change.Count;
            }

            quests[goals.Key] = quest with { Counts = counts };
        }
    }

    // Gives an existing character what is due to it, and returns all it has.
    private CharacterQuests GiveDueLocked(uint characterId, QuestCatalog catalog, ClientClock clock, DateTimeOffset now)
    {
        var quests = QuestsLocked(characterId);
        var level = _characters[characterId].Info.Level;
        var given = QuestRules.Due(catalog, level, [.. quests.Values], clock, now);
        foreach (var quest in given)
        {
            quests[quest.QuestId] = quest;
        }

        return new CharacterQuests(level, [.. quests.Values]) { Given = given };
    }
}
