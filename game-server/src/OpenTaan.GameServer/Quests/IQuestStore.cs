using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Inventories;

namespace OpenTaan.GameServer.Quests;

/// <summary>Keeps the quests each character was given.</summary>
public interface IQuestStore
{
    /// <summary>
    /// Gives a character every quest of <paramref name="catalog"/> due to it, in one step with
    /// the reading of those it has, so that however many ask at once give each quest once.
    /// </summary>
    /// <param name="characterId">The character.</param>
    /// <param name="catalog">The quests the host offers.</param>
    /// <param name="clock">Tells the days apart, for the quests given each day.</param>
    /// <param name="now">When they are given.</param>
    /// <param name="cancellationToken">Stops waiting.</param>
    /// <returns>All its quests after it, or null for a character that does not exist.</returns>
    ValueTask<CharacterQuests?> GiveDueAsync(uint characterId, QuestCatalog catalog, ClientClock clock, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Drops one of a character's quests, and what was done of it.</summary>
    /// <param name="characterId">The character.</param>
    /// <param name="questId">The quest.</param>
    /// <param name="catalog">The quests the host offers.</param>
    /// <param name="clock">Tells the days apart: a daily quest cannot be dropped on the day it is given.</param>
    /// <param name="now">When it is dropped.</param>
    /// <param name="cancellationToken">Stops waiting.</param>
    /// <returns>Whether it was dropped; when it was not, nothing changed.</returns>
    ValueTask<bool> DropAsync(uint characterId, uint questId, QuestCatalog catalog, ClientClock clock, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// Gives a character the reward of a quest it has done, notes the quest claimed, gives it
    /// the quests due to it then, and records the claim: all of it or none.
    /// </summary>
    /// <param name="characterId">The character.</param>
    /// <param name="claim">The quest and what it gives.</param>
    /// <param name="catalog">The quests the host offers.</param>
    /// <param name="clock">Tells the days apart, for the quests given each day.</param>
    /// <param name="now">When it is claimed.</param>
    /// <param name="cancellationToken">Stops waiting.</param>
    ValueTask<QuestClaim> ClaimAsync(uint characterId, QuestReceipt claim, QuestCatalog catalog, ClientClock clock, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Notes that a character has done a goal of one of its quests once more.</summary>
    /// <param name="characterId">The character.</param>
    /// <param name="questId">The quest.</param>
    /// <param name="goal">The goal's place in the quest.</param>
    /// <param name="catalog">The quests the host offers.</param>
    /// <param name="cancellationToken">Stops waiting.</param>
    /// <returns>What changed, or null when nothing did: the character does not have the quest now, or has done the goal as often as it asks.</returns>
    ValueTask<QuestGains?> CountAsync(uint characterId, uint questId, byte goal, QuestCatalog catalog, CancellationToken cancellationToken);
}

/// <summary>What a claim is to give.</summary>
/// <param name="Quest">The quest.</param>
/// <param name="Rewards">Its rewards, the one the player chose among them.</param>
/// <param name="Doubled">Whether they are given twice over.</param>
/// <param name="Grants">The items among them, as many as are to be given, where they are to go.</param>
public sealed record QuestReceipt(QuestDefinition Quest, IReadOnlyList<QuestRewardDefinition> Rewards, bool Doubled, IReadOnlyList<ItemGrant> Grants);

/// <summary>What became of a claim.</summary>
public enum QuestClaimOutcome : byte
{
    /// <summary>The character has the reward, and the quest is claimed.</summary>
    Claimed,

    /// <summary>The character does not have the quest now.</summary>
    NoSuchQuest,

    /// <summary>Not all of its goals are done; nothing changed.</summary>
    NotDone,

    /// <summary>The items did not all fit; nothing changed.</summary>
    InventoryFull,
}

/// <summary>What became of a claim and, once claimed, what it changed.</summary>
/// <param name="Outcome">What became of it.</param>
/// <param name="LevelBefore">The character's level before the reward; 0 unless claimed.</param>
/// <param name="Progress">The character's gold and experience after it, or null unless claimed.</param>
/// <param name="Quests">Its quests after it, with those given to it then, or null unless claimed.</param>
/// <param name="Items">Every item the character owns after it, as <see cref="IInventoryStore.ReadItemsAsync"/> orders them; none unless claimed.</param>
/// <param name="Changed">The inventories the reward changed, whose contents the client is to be sent again; none unless claimed.</param>
public sealed record QuestClaim(
    QuestClaimOutcome Outcome,
    ushort LevelBefore,
    CharacterProgress? Progress,
    CharacterQuests? Quests,
    IReadOnlyList<StoredItem> Items,
    IReadOnlySet<InventoryKind> Changed)
{
    /// <summary>A claim that changed nothing, for <paramref name="outcome"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="outcome"/> is <see cref="QuestClaimOutcome.Claimed"/>.</exception>
    public static QuestClaim Refused(QuestClaimOutcome outcome) =>
        outcome == QuestClaimOutcome.Claimed
            ? throw new ArgumentOutOfRangeException(nameof(outcome), outcome, "A refusal gives a reason.")
            : new(outcome, 0, null, null, [], new HashSet<InventoryKind>());
}
