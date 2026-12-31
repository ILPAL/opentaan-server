using System.Text.Json.Serialization;

namespace OpenTaan.GameServer.Quests;

/// <summary>One reward a quest gives or lets the player choose.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(ExperienceReward), "experience")]
[JsonDerivedType(typeof(GoldReward), "gold")]
[JsonDerivedType(typeof(LevelExperienceReward), "levelExperience")]
[JsonDerivedType(typeof(ItemReward), "item")]
public abstract record QuestRewardDefinition;

/// <summary>A reward with a base amount, before any bonus.</summary>
public abstract record AmountReward(uint Amount) : QuestRewardDefinition;

/// <summary>A fixed amount of experience.</summary>
public sealed record ExperienceReward(uint Amount) : AmountReward(Amount);

/// <summary>Gold.</summary>
public sealed record GoldReward(uint Amount) : AmountReward(Amount);

/// <summary>Experience at the base amount through level 2, then 5% more than the level before up to level 71.</summary>
public sealed record LevelExperienceReward(uint Amount) : AmountReward(Amount);

/// <summary>A stack of an item. Without a number of days it lasts for ever.</summary>
public sealed record ItemReward(uint ItemId, ushort Quantity = 1, ushort? Days = null) : QuestRewardDefinition;
