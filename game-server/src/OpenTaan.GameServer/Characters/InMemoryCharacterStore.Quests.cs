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
            if (!_characters.TryGetValue(characterId, out var character))
            {
                return ValueTask.FromResult<CharacterQuests?>(null);
            }

            if (!_quests.TryGetValue(characterId, out var quests))
            {
                _quests.Add(characterId, quests = []);
            }

            var level = character.Info.Level;
            foreach (var given in QuestRules.Due(catalog, level, [.. quests.Values], clock, now))
            {
                quests[given.QuestId] = given;
            }

            return ValueTask.FromResult<CharacterQuests?>(new CharacterQuests(level, [.. quests.Values]));
        }
    }

    public ValueTask<bool> DropAsync(uint characterId, uint questId, QuestCatalog catalog, ClientClock clock, DateTimeOffset now, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            if (_quests.GetValueOrDefault(characterId)?.GetValueOrDefault(questId) is not { } quest || !QuestRules.MayDrop(catalog, quest, clock, now))
            {
                return ValueTask.FromResult(false);
            }

            _quests[characterId][questId] = StoredQuest.Given(questId, quest.TakenAt) with { State = QuestState.Dropped, EndedAt = now };
            return ValueTask.FromResult(true);
        }
    }
}
