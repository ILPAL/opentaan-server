namespace OpenTaan.GameServer.Quests;

/// <summary>How a quest a character was given stands.</summary>
public enum QuestState : byte
{
    /// <summary>The character has it, done or not.</summary>
    Active,

    /// <summary>The character was given its reward.</summary>
    Claimed,

    /// <summary>Its player gave it up.</summary>
    Dropped,
}

/// <summary>A quest a character was given, as it is kept.</summary>
/// <param name="QuestId">Which quest of the host's file it is.</param>
/// <param name="State">How it stands.</param>
/// <param name="TakenAt">When it was given, the last time it was.</param>
/// <param name="EndedAt">When it was claimed or dropped, or null while it is active.</param>
/// <param name="Counts">How often each goal was done, by its place in the quest's list; a goal not begun has none.</param>
public sealed record StoredQuest(uint QuestId, QuestState State, DateTimeOffset TakenAt, DateTimeOffset? EndedAt, IReadOnlyDictionary<byte, ushort> Counts)
{
    /// <summary>A quest given at <paramref name="takenAt"/>, with nothing done yet.</summary>
    public static StoredQuest Given(uint questId, DateTimeOffset takenAt) => new(questId, QuestState.Active, takenAt, null, new Dictionary<byte, ushort>());

    /// <summary>Whether <paramref name="other"/> is the same quest, as far along.</summary>
    public bool Equals(StoredQuest? other) =>
        other is not null && QuestId == other.QuestId && State == other.State && TakenAt == other.TakenAt && EndedAt == other.EndedAt
        && Counts.Count == other.Counts.Count
        && Counts.All(count => other.Counts.TryGetValue(count.Key, out var same) && same == count.Value);

    public override int GetHashCode() => HashCode.Combine(QuestId, State, TakenAt, EndedAt, Counts.Count);
}

/// <summary>The quests a character was given, in the order of their ids, and the level that decides what else it can have.</summary>
/// <param name="Level">The character's level.</param>
/// <param name="Quests">Every quest it was given, however it stands.</param>
public sealed record CharacterQuests(ushort Level, IReadOnlyList<StoredQuest> Quests)
{
    /// <summary>Those of them it was given just now, in the order of the host's file.</summary>
    public IReadOnlyList<StoredQuest> Given { get; init; } = [];
}
