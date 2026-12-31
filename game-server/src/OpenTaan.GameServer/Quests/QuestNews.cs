using OpenTaan.GameServer.Sessions;

namespace OpenTaan.GameServer.Quests;

/// <summary>Tells a character what changed about its quests, however it was paid.</summary>
public sealed class QuestNews(QuestCatalog catalog, IQuestStore store, ClientClock clock, TimeProvider time)
{
    internal QuestBook Book { get; } = new(catalog, clock);

    /// <summary>Gives the quests a card's experience opened and tells of the levels it reached.</summary>
    internal async ValueTask LevelRoseAsync(ClientSession session, byte slot, uint characterId, ushort levelBefore, CancellationToken cancellationToken)
    {
        if (catalog.Count > 0
            && await store.GiveDueAsync(characterId, catalog, clock, time.GetUtcNow(), cancellationToken).ConfigureAwait(false) is { } character)
        {
            Send(session, slot, new QuestGains(character, levelBefore, []));
        }
    }

    internal void Send(ClientSession session, byte slot, QuestGains gains)
    {
        foreach (var packet in ClientQuests.NewsOf(slot, catalog, gains))
        {
            session.Send(packet);
        }
    }
}
