using OpenTaan.GameServer.Characters;

namespace OpenTaan.GameServer.Quests;

/// <summary>One quest as the host defines it, before any character takes it on.</summary>
public sealed record QuestDefinition(uint Id, string Title, string Description)
{
    /// <summary>Whether the quest is offered each day.</summary>
    public bool Daily { get; init; }

    /// <summary>The quest whose reward the character must claim first, if any.</summary>
    public uint? After { get; init; }

    /// <summary>The first level at which the character can take the quest.</summary>
    public ushort MinimumLevel { get; init; } = Character.StartingLevel;

    /// <summary>All must be met. A daily quest without goals is done as soon as it is given.</summary>
    public IReadOnlyList<QuestGoal> Goals { get; init; } = [];

    /// <summary>What the character gets on a claim.</summary>
    public IReadOnlyList<QuestRewardDefinition> Rewards { get; init; } = [];

    /// <summary>What the player also picks one of, if any.</summary>
    public IReadOnlyList<QuestRewardDefinition> Choices { get; init; } = [];
}
