namespace OpenTaan.Protocol.Quests;

/// <summary>What a quest reward gives, as the client numbers it.</summary>
public enum QuestRewardKind : byte
{
    /// <summary>Experience.</summary>
    Experience = 1,

    /// <summary>Gold.</summary>
    Gold = 2,

    /// <summary>An item.</summary>
    Item = 3,

    /// <summary>An event banner. It gives nothing.</summary>
    Event = 4,

    /// <summary>Experience, more the higher the character's level.</summary>
    LevelExperience = 5,
}
