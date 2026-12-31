using OpenTaan.GameServer.Matches;
using OpenTaan.Protocol.Quests;

namespace OpenTaan.GameServer.Quests;

/// <summary>The rules of being given a quest, doing it and dropping it, which every store applies.</summary>
/// <remarks>
/// Days are those of the host's calendar, and are compared as dates: the day the clocks
/// change is one day, however many hours it has.
/// </remarks>
internal static class QuestRules
{
    /// <summary>
    /// The quests to give a character at <paramref name="level"/> that was given
    /// <paramref name="owned"/> before, in the order of the host's file.
    /// </summary>
    /// <remarks>
    /// The client has no way to ask for a quest, so a character is given each as soon as it
    /// can have it. One it has is never given again: a daily quest not done by the end of its
    /// day stays, in place of the next day's.
    /// </remarks>
    internal static IReadOnlyList<StoredQuest> Due(QuestCatalog catalog, ushort level, IReadOnlyList<StoredQuest> owned, ClientClock clock, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(owned);
        ArgumentNullException.ThrowIfNull(clock);

        var before = owned.ToDictionary(quest => quest.QuestId);
        var today = clock.DayOf(now);
        return
        [
            .. catalog.Quests
                .Where(quest => level >= quest.MinimumLevel
                    && (quest.After is not { } earlier || before.GetValueOrDefault(earlier) is { State: QuestState.Claimed })
                    && IsDueAgain(quest, before.GetValueOrDefault(quest.Id)))
                .Select(quest => StoredQuest.Given(quest.Id, now)),
        ];

        bool IsDueAgain(QuestDefinition quest, StoredQuest? last) => last switch
        {
            null => true,

            // By the day it was given, not the day it was claimed, so that claiming
            // yesterday's today does not cost today's.
            { State: QuestState.Claimed } => quest.Daily && clock.DayOf(last.TakenAt) < today,
            { State: QuestState.Dropped, EndedAt: { } dropped } => clock.DayOf(dropped) < today,
            _ => false,
        };
    }

    /// <summary>
    /// Whether a character may drop <paramref name="quest"/>: one it has, that the host still
    /// offers, and not a daily quest on the day it was given, which the client's message for a
    /// refusal says.
    /// </summary>
    internal static bool MayDrop(QuestCatalog catalog, StoredQuest? quest, ClientClock clock, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(clock);
        return quest is { State: QuestState.Active }
            && catalog.Find(quest.QuestId) is { } definition
            && !(definition.Daily && clock.DayOf(quest.TakenAt) >= clock.DayOf(now));
    }

    /// <summary>The counts a match changes among the quests the character already has.</summary>
    internal static IReadOnlyList<GoalChange> Advance(QuestCatalog catalog, IEnumerable<StoredQuest> owned, MatchPayment payment, uint guildPoints)
    {
        var changed = new List<GoalChange>();
        foreach (var quest in owned)
        {
            if (quest.State != QuestState.Active || catalog.Find(quest.QuestId) is not { } definition)
            {
                continue;
            }

            for (byte index = 0; index < definition.Goals.Count; index++)
            {
                var gain = GainOf(definition.Goals[index], payment.Deeds!, payment.Won, guildPoints);
                if (Gained(definition, quest, index, gain) is { } change)
                {
                    changed.Add(change);
                }
            }
        }

        return changed;
    }

    /// <summary>The count that doing <paramref name="goal"/> of quest <paramref name="questId"/> once more changes, or null when it changes none.</summary>
    internal static GoalChange? DoneOnce(QuestCatalog catalog, IEnumerable<StoredQuest> owned, uint questId, byte goal) =>
        catalog.Find(questId) is { } definition && goal < definition.Goals.Count
            && owned.FirstOrDefault(quest => quest.QuestId == questId) is { State: QuestState.Active } quest
            ? Gained(definition, quest, goal, gain: 1)
            : null;

    private static GoalChange? Gained(QuestDefinition definition, StoredQuest quest, byte goal, uint gain)
    {
        var before = quest.Counts.GetValueOrDefault(goal);
        var count = (ushort)Math.Min((ulong)before + gain, TargetOf(definition.Goals[goal]));
        return count > before ? new GoalChange(quest.QuestId, goal, count) : null;
    }

    private static uint GainOf(QuestGoal goal, QuestDeeds deeds, bool won, uint guildPoints) => goal switch
    {
        PlayMatchesGoal play when (!play.MustWin || won)
            && (play.Mode is null || play.Mode == deeds.Teams?.Mode)
            && (play.TeamSize is null || play.TeamSize == deeds.Teams?.TeamSize) => 1,
        PlayMapGoal play when (!play.MustWin || won) && deeds.Teams is { } teams
            && (play.Map == teams.PickedMap || play.Map == teams.PlayedMap) => 1,
        PlayWeaponGoal play when (!play.MustWin || won) && play.Weapon == deeds.Weapon => 1,
        PlayWithFriendGoal when deeds.WithFriend => 1,
        KillGoal => deeds.Kills,
        CatchItemBoxesGoal { By: ItemBoxCatch.Ghost } when deeds.Teams is not null => deeds.BoxesByGhost,
        CatchItemBoxesGoal { By: ItemBoxCatch.Shot } when deeds.Teams is not null => deeds.BoxesByShot,
        EarnGuildPointsGoal => guildPoints,
        _ => 0,
    };

    /// <summary>Whether a character at <paramref name="level"/> has done all <paramref name="definition"/> asks for. A quest with no goals is done as it is given.</summary>
    internal static bool IsDone(QuestDefinition definition, StoredQuest quest, ushort level)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(quest);
        return definition.Goals
            .Select((goal, index) => (Goal: goal, Counted: quest.Counts.GetValueOrDefault((byte)index)))
            .All(goal => CountOf(goal.Goal, goal.Counted, level) >= TargetOf(goal.Goal));
    }

    /// <summary>
    /// The experience and gold <paramref name="rewards"/> pay a character at
    /// <paramref name="level"/>, all together, twice over when <paramref name="doubled"/>.
    /// </summary>
    /// <remarks>The client prints each amount as it works it out itself, so the sums are the client's.</remarks>
    internal static Earning PayOf(IEnumerable<QuestRewardDefinition> rewards, bool doubled, ushort level)
    {
        ArgumentNullException.ThrowIfNull(rewards);

        ulong experience = 0;
        ulong gold = 0;
        foreach (var reward in rewards)
        {
            experience += reward switch
            {
                ExperienceReward flat => flat.Amount,
                LevelExperienceReward rising => LevelExperienceOf(rising.Amount, level),
                _ => 0,
            };
            gold += reward is GoldReward paid ? paid.Amount : 0;
        }

        var times = doubled ? 2u : 1u;
        return new Earning((uint)Math.Min(experience * times, uint.MaxValue), (uint)Math.Min(gold * times, uint.MaxValue));
    }

    /// <summary>
    /// What <paramref name="amount"/> of experience that rises with the level is worth at
    /// <paramref name="level"/>: 5% more than at the level before from level 3 to 71, to the
    /// nearest ten, and the amount itself below that.
    /// </summary>
    internal static uint LevelExperienceOf(uint amount, ushort level)
    {
        const ushort LastFlatLevel = 2;
        const ushort LastRisingLevel = 71;
        if (level <= LastFlatLevel)
        {
            return amount;
        }

        // Step by step and in single precision, as the client does it: anything finer comes to
        // ten more or less for some amounts.
        float worth = amount;
        for (var reached = LastFlatLevel; reached < Math.Min(level, LastRisingLevel); reached++)
        {
            worth *= 1.05f;
        }

        return 10 * (uint)((worth * 0.1f) + 0.5f);
    }

    /// <summary>How often <paramref name="goal"/> must be done; a level is reached once.</summary>
    internal static ushort TargetOf(QuestGoal goal) => goal switch
    {
        TimesGoal times => times.Times,
        EarnGuildPointsGoal guild => guild.Points,
        ReachLevelGoal => 1,
        _ => throw new ArgumentOutOfRangeException(nameof(goal), goal, "No quest has such a goal."),
    };

    /// <summary>
    /// How much of <paramref name="goal"/> a character at <paramref name="level"/> has done,
    /// and never more than it asks for.
    /// </summary>
    /// <param name="goal">The goal.</param>
    /// <param name="counted">How often it was counted. A level is not: the character has it or not.</param>
    /// <param name="level">The character's level.</param>
    internal static ushort CountOf(QuestGoal goal, ushort counted, ushort level) =>
        goal is ReachLevelGoal reach
            ? (ushort)(level >= reach.Level ? 1 : 0)
            : Math.Min(counted, TargetOf(goal));
}
