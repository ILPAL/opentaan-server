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
}
