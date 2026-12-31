namespace OpenTaan.Protocol.Quests;

/// <summary>How a claim for a quest's reward went.</summary>
public enum QuestRewardStatus : byte
{
    /// <summary>
    /// The client removes the quest, notes it completed and prints its rewards and the player's choice.
    /// </summary>
    Given = 0,

    /// <summary>The claim failed.</summary>
    Failed = 1,

    /// <summary>The inventory has no room for the reward.</summary>
    InventoryFull = 2,
}
