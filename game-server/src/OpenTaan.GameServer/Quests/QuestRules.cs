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
