using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Inventories;
using OpenTaan.GameServer.Rooms;
using OpenTaan.Protocol.Quests;
using OpenTaan.Protocol.Rooms;

namespace OpenTaan.GameServer.Quests;

/// <summary>The quests a host offers, in the order the client lists them.</summary>
/// <remarks>
/// The whole list travels in one <see cref="PcUpdateQuestList"/>. The limits on the
/// list, its text and its entries keep that packet within the client's receive buffer.
/// The client never reads a packet that does not fit.
/// </remarks>
public sealed class QuestCatalog
{
    /// <summary>The most quests that may travel together, even with every quest also listed as completed.</summary>
    public const int MaxQuests = 64;

    /// <summary>The most UTF-16 code units a title may take in the list.</summary>
    public const int MaxTitleLength = 40;

    /// <summary>The most UTF-16 code units a description may take in the list.</summary>
    public const int MaxDescriptionLength = 200;

    /// <summary>The most goals a quest may carry in the list.</summary>
    public const int MaxGoals = 8;

    /// <summary>The most entries in each of a quest's two lists of rewards.</summary>
    public const int MaxRewards = 8;

    /// <summary>The client prints a signed 32-bit amount, even after the increase for level and a daily quest's doubling.</summary>
    public const uint MaxAmount = 10_000_000;

    /// <summary>A daily quest's doubled quantity must still fit in one stack.</summary>
    public const ushort MaxQuantity = ushort.MaxValue / 2;

    /// <summary>The client takes this quest's description for a format string.</summary>
    private const uint FormatStringQuest = 10;

    /// <summary>The last of the random maps, after which the client has none.</summary>
    private const ushort LastMap = 203;

    /// <summary>The last weapon a player may pick. The client crashes on a weapon it does not know.</summary>
    private const ushort LastWeapon = 11;

    /// <summary>Half the room's slots are on each team.</summary>
    private const int MaxTeamSize = GameSlotInfo.SlotCount / 2;

    /// <summary>The player must have someone else show the emotion too.</summary>
    private const int MinPlayers = 2;

    private readonly Dictionary<uint, QuestDefinition> _byId = [];

    /// <summary>The quests in the file, checked against the items and maps the server knows.</summary>
    /// <exception cref="ArgumentException">The list is empty or too long, or a quest cannot be used.</exception>
    public QuestCatalog(IReadOnlyList<QuestDefinition> quests, ItemTable items, RoomOptions rooms)
    {
        ArgumentNullException.ThrowIfNull(quests);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(rooms);
        if (quests.Count is 0 or > MaxQuests)
        {
            throw new ArgumentException($"A quest file must hold 1 to {MaxQuests} quests. It holds {quests.Count}.", nameof(quests));
        }

        foreach (var quest in quests)
        {
            if (!_byId.TryAdd(quest.Id, quest))
            {
                throw new ArgumentException($"Quest {quest.Id} is listed twice. Each id may appear only once.", nameof(quests));
            }

            var problem = Problem(quest)
                ?? quest.Goals.Select(goal => GoalProblem(goal, rooms)).FirstOrDefault(reason => reason is not null)
                ?? quest.Rewards.Concat(quest.Choices).Select(reward => RewardProblem(reward, items)).FirstOrDefault(reason => reason is not null);
            if (problem is not null)
            {
                throw new ArgumentException($"Quest {quest.Id} cannot be used: {problem}.", nameof(quests));
            }
        }

        // A quest may wait for one listed later in the file.
        foreach (var quest in quests)
        {
            CheckAfter(quest);
        }

        Quests = [.. quests];
    }

    private QuestCatalog()
    {
    }

    /// <summary>The catalog of a host who names no quest file.</summary>
    public static QuestCatalog None { get; } = new();

    /// <summary>How many quests the host offers.</summary>
    public int Count => Quests.Count;

    /// <summary>The quests in the order the file gives them.</summary>
    public IReadOnlyList<QuestDefinition> Quests { get; } = [];

    /// <summary>The quest with <paramref name="id"/>, or null when there is none.</summary>
    public QuestDefinition? Find(uint id) => _byId.GetValueOrDefault(id);

    /// <summary>Reads the file the quest settings name, or returns <see cref="None"/> when they name none.</summary>
    /// <param name="quests">The quest settings.</param>
    /// <param name="contentRoot">Where a relative path is looked for first.</param>
    /// <param name="items">The items a quest can give.</param>
    /// <param name="rooms">The room settings, which say which maps a player can pick.</param>
    /// <param name="found">Where the file was found, or null when none is named or it was not found.</param>
    /// <param name="problem">Why the server refuses to start with the file.</param>
    /// <returns>The quests, or null when the file named cannot be used.</returns>
    public static QuestCatalog? LoadConfigured(
        IConfigurationSection quests, string contentRoot, ItemTable items, IConfigurationSection rooms, out string? found, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(quests);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(rooms);
        const string Setting = $"{QuestOptions.Section}:{nameof(QuestOptions.File)}";

        found = null;
        problem = null;
        var file = quests[nameof(QuestOptions.File)];
        if (string.IsNullOrEmpty(file))
        {
            return None;
        }

        found = LocalFiles.Locate(file, contentRoot);
        if (found is null)
        {
            problem = $"{Setting} names {file}, which is not in {contentRoot} or any folder above it";
            return null;
        }

        IReadOnlyList<QuestDefinition> definitions = [];
        var refusal = ClientDataFile.TryRead(found, out var bytes) ?? QuestsJson.TryRead(bytes, out definitions);
        QuestCatalog? catalog = null;
        if (refusal is null)
        {
            try
            {
                catalog = new QuestCatalog(definitions, items, rooms.Get<RoomOptions>() ?? new RoomOptions());
            }
            catch (ArgumentException exception)
            {
                refusal = exception.Message;
            }
        }

        problem = refusal is null ? null : $"The quests in {found} cannot be used: {refusal}";
        return catalog;
    }

    private static string? Problem(QuestDefinition quest) =>
        quest.Id is 0 or FormatStringQuest ? $"use a positive id other than {FormatStringQuest}"
        : string.IsNullOrWhiteSpace(quest.Title) || quest.Title.Length > MaxTitleLength ? $"the title must have text and be at most {MaxTitleLength} characters long"
        : quest.Title.Any(char.IsControl) ? "the title must have no control characters"
        : string.IsNullOrWhiteSpace(quest.Description) || quest.Description.Length > MaxDescriptionLength ? $"the description must have text and be at most {MaxDescriptionLength} characters long"
        : quest.Description.Any(c => char.IsControl(c) && c is not ('\r' or '\n')) ? "the only control characters allowed in the description are carriage return and line feed"
        : quest.Goals.Count > MaxGoals ? $"it may have at most {MaxGoals} goals"
        : quest.Goals.OfType<ReachLevelGoal>().Count() > 1 ? "it may ask for one level, as the highest takes in the others"
        : quest.Goals.OfType<ShowEmotionGoal>().Count() > 1 ? "it may ask for one emotion, as the client adds up the players of several"
        : quest.Rewards.Count > MaxRewards ? $"it may have at most {MaxRewards} rewards"
        : quest.Choices.Count > MaxRewards ? $"it may have at most {MaxRewards} choices"
        : quest.Goals.Count == 0 && !quest.Daily ? "only a daily quest may have no goals"
        : quest.Rewards.Count == 0 && quest.Choices.Count == 0 ? "it must give a reward or offer a choice"
        : quest.Choices.Count == 1 ? "a single choice belongs in rewards, or give at least two choices"
        : LevelProblem("minimumLevel", quest.MinimumLevel);

    private static string? LevelProblem(string field, ushort level) =>
        level is < Character.StartingLevel or > LevelTable.LastLevel
            ? $"{field} must be from {Character.StartingLevel} to {LevelTable.LastLevel}"
            : null;

    private static string? GoalProblem(QuestGoal goal, RoomOptions rooms) => goal switch
    {
        TimesGoal { Times: 0 } => "times must be at least 1",
        EarnGuildPointsGoal { Points: 0 } => "points must be at least 1",
        ReachLevelGoal reach => LevelProblem("reachLevel", reach.Level),
        ShowEmotionGoal { Players: < MinPlayers or > GameSlotInfo.SlotCount } => $"players must be from {MinPlayers} to {GameSlotInfo.SlotCount}",
        ShowEmotionGoal emotion when !Enum.IsDefined(emotion.Emotion) => "emotion must name a waiting room emotion",
        PlayMatchesGoal { TeamSize: < 1 or > MaxTeamSize } => $"teamSize must be from 1 to {MaxTeamSize} or left out",
        PlayMatchesGoal { Mode: { } mode } when !Enum.IsDefined(mode) => "mode must name a game mode or be left out",
        PlayMapGoal { Map: > LastMap } map => $"map {map.Map} is past {LastMap}, the last the client can name in a quest",
        PlayMapGoal map when !rooms.MapsByChannelMode.Values.Any(maps => maps.Contains(map.Map)) =>
            $"map {map.Map} must be offered by a channel mode in {RoomOptions.Section}:{nameof(RoomOptions.MapsByChannelMode)}",
        PlayWeaponGoal { Weapon: > LastWeapon } => $"weapon must be from 0 to {LastWeapon}",
        CatchItemBoxesGoal boxes when !CatchItemBoxesGoal.Allows(boxes.By) => "item boxes must be caught by ghost or shot",
        _ => null,
    };

    private static string? RewardProblem(QuestRewardDefinition reward, ItemTable items) => reward switch
    {
        AmountReward { Amount: 0 or > MaxAmount } => $"amount must be from 1 to {MaxAmount}",
        ItemReward item when items.Count == 0 => $"giving item {item.ItemId} needs a table in {ItemOptions.Section}:{nameof(ItemOptions.DefinitionsFile)}",
        ItemReward item when items.Find(item.ItemId) is null => $"item {item.ItemId} must be in the item table",
        ItemReward { Quantity: 0 or > MaxQuantity } => $"quantity must be from 1 to {MaxQuantity}",
        ItemReward { Days: 0 } => "days must be at least 1 or left out for an item that lasts for ever",
        ItemReward { Quantity: > 1 } item when items.Find(item.ItemId)!.Part is not null => $"quantity must be 1, as item {item.ItemId} is worn; list it once for each",
        ItemReward { Days: not null } item when items.Find(item.ItemId)!.Type == ItemType.BingoMaterial => $"days must be left out, as item {item.ItemId} is a bingo material, which never expires",
        _ => null,
    };

    private void CheckAfter(QuestDefinition quest)
    {
        var seen = new HashSet<uint> { quest.Id };
        while (quest.After is { } id)
        {
            if (quest.Id == id)
            {
                throw new ArgumentException($"Quest {quest.Id} cannot wait for itself. Set 'after' to another quest's id or leave it out.");
            }

            if (Find(id) is not { } earlier)
            {
                throw new ArgumentException($"Quest {quest.Id} needs an 'after' id from this file. Quest {id} is missing.");
            }

            if (earlier.Daily)
            {
                throw new ArgumentException($"Quest {quest.Id} cannot wait for daily quest {id}. Set 'after' to a quest that is not daily.");
            }

            if (!seen.Add(id))
            {
                throw new ArgumentException($"Quest {quest.Id} waits for quest {id} in a circle. The chain of quests must have a first quest.");
            }

            quest = earlier;
        }
    }
}
