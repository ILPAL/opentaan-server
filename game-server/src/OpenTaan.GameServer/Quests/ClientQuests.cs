using OpenTaan.Protocol;
using OpenTaan.Protocol.Accounts;
using OpenTaan.Protocol.Quests;

namespace OpenTaan.GameServer.Quests;

/// <summary>A character's quests as its client is sent them.</summary>
internal static class ClientQuests
{
    /// <summary>
    /// The group of every quest that is not a daily one. The client lists the groups in rising
    /// order, so the daily quests head the list; 2 would hide the button to drop a quest.
    /// </summary>
    internal const byte OtherSortGroup = 3;

    /// <summary>
    /// The list of the character in <paramref name="slot"/>: the quests it has now, and which
    /// it has been rewarded for. A quest the host no longer offers is in neither.
    /// </summary>
    internal static PcUpdateQuestList ListOf(byte slot, QuestCatalog catalog, CharacterQuests character)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(character);

        var given = character.Quests.ToDictionary(quest => quest.QuestId);
        return new PcUpdateQuestList(
            slot,
            [
                .. catalog.Quests
                    .Select((definition, place) => (Definition: definition, Place: (ushort)place, Quest: given.GetValueOrDefault(definition.Id)))
                    .Where(quest => quest.Quest is { State: QuestState.Active })
                    .Select(quest => InfoOf(quest.Definition, quest.Place, quest.Quest!, character.Level)),
            ],
            [.. catalog.Quests.Select(quest => quest.Id).Where(id => given.GetValueOrDefault(id) is { State: QuestState.Claimed })]);
    }

    /// <summary>A quest given to the character in <paramref name="slot"/> since its list was sent. The client adds it at the end and marks it new.</summary>
    internal static QcStart StartOf(byte slot, QuestCatalog catalog, StoredQuest quest, ushort level)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(quest);

        var place = catalog.Quests.TakeWhile(definition => definition.Id != quest.QuestId).Count();
        return new QcStart(slot, quest.QuestId, InfoOf(catalog.Quests[place], (ushort)place, quest, level));
    }

    /// <summary>
    /// What the client is told when the character in <paramref name="slot"/> rises from
    /// <paramref name="levelBefore"/>: each goal of a level it has now reached, and each quest
    /// that finishes.
    /// </summary>
    internal static IEnumerable<IPacket> LevelNewsOf(byte slot, QuestCatalog catalog, CharacterQuests character, ushort levelBefore)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(character);

        // One given just now is sent whole, with the level as it is.
        foreach (var quest in character.Quests.Where(quest => quest.State == QuestState.Active && !character.Given.Contains(quest)))
        {
            if (catalog.Find(quest.QuestId) is not { } definition)
            {
                continue;
            }

            var reached = Enumerable.Range(0, definition.Goals.Count)
                .Where(index => definition.Goals[index] is ReachLevelGoal goal && goal.Level > levelBefore && goal.Level <= character.Level)
                .ToArray();
            foreach (var index in reached)
            {
                yield return new QcObjectiveUpdate(slot, quest.QuestId, (uint)index, Count: 1, Field20: 0, Field24: 0);
            }

            if (reached.Length > 0 && QuestRules.IsDone(definition, quest, character.Level))
            {
                yield return new QcComplete(slot, quest.QuestId);
            }
        }
    }

    /// <summary>A quest as the client shows it, with how far a character at <paramref name="level"/> has got.</summary>
    /// <param name="definition">The quest.</param>
    /// <param name="place">Its place in the host's file, which is its place in its group.</param>
    /// <param name="quest">The quest as the character has it.</param>
    /// <param name="level">The character's level.</param>
    internal static QuestInfo InfoOf(QuestDefinition definition, ushort place, StoredQuest quest, ushort level)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(quest);

        return new QuestInfo(
            definition.Id,
            definition.Title,
            definition.Daily ? QuestInfo.DailySortGroup : OtherSortGroup,
            IsEvent: false,
            definition.Description,
            place,
            Field1C: 0,
            Field20: 0,
            [.. definition.Rewards.Select(RewardOf)],
            [.. definition.Choices.Select(RewardOf)],
            [.. definition.Goals.Select((goal, index) => ObjectiveOf(goal, quest.Counts.GetValueOrDefault((byte)index), level))],
            CurrentStep: 0);
    }

    /// <summary>A reward as the client shows it.</summary>
    /// <remarks>
    /// An item that lasts a number of days counts them from the claim, so it has no expiry
    /// until then; the client shows none in the list.
    /// </remarks>
    internal static QuestReward RewardOf(QuestRewardDefinition reward) => reward switch
    {
        ExperienceReward experience => Amount(QuestRewardKind.Experience, experience.Amount),
        GoldReward gold => Amount(QuestRewardKind.Gold, gold.Amount),
        LevelExperienceReward experience => Amount(QuestRewardKind.LevelExperience, experience.Amount),
        ItemReward item => new QuestReward(QuestRewardKind.Item, item.ItemId, item.Quantity, GameDateTime.Never, Gender.Unspecified),
        _ => throw new ArgumentOutOfRangeException(nameof(reward), reward, "The client has no such reward."),
    };

    private static QuestReward Amount(QuestRewardKind kind, uint amount) => new(kind, amount, Quantity: 0, GameDateTime.Never, Gender.Unspecified);

    // Every goal is in step 0, which is always under way: a quest's goals are done in any order.
    private static QuestObjective ObjectiveOf(QuestGoal goal, ushort counted, ushort level)
    {
        var count = QuestRules.CountOf(goal, counted, level);
        var target = QuestRules.TargetOf(goal);
        return goal switch
        {
            PlayMatchesGoal play => new QOjtParamGameType(
                0, 0, count, target, 0, play.MustWin, play.Mode is { } mode ? (ushort)mode : QOjtParamGameType.AnyMode, play.TeamSize ?? 0),
            PlayMapGoal play => new QOjtParamGameMap(0, 0, count, target, 0, play.MustWin, play.Map),
            PlayWeaponGoal play => new QOjtParamGameWeapon(0, 0, count, target, 0, play.MustWin, play.Weapon),
            PlayWithFriendGoal => new QOjtParamFriend(0, 0, count, target, 0, PlayWithCondition.Friend, CharacterId: 0),
            CatchItemBoxesGoal boxes => new QOjtParamEatItemBox(0, 0, count, target, 0, boxes.By),
            KillGoal => new QOjtParamKillEnemy(0, 0, count, target, 0),
            EarnGuildPointsGoal => new QOjtParamGuildPoint(0, 0, count, target, 0),
            ReachLevelGoal reach => new QOjtParamAchieveLevel(0, 0, count, target, 0, reach.Level),
            ShowEmotionGoal show => new QOjtParamEmotion(0, 0, count, target, 0, Field14: 0, show.Emotion, show.Players),
            _ => throw new ArgumentOutOfRangeException(nameof(goal), goal, "The client has no such goal."),
        };
    }
}
