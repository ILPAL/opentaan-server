using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol.Quests;

namespace OpenTaan.GameServer.Quests;

/// <summary>The quests of the characters a connection plays: giving them, sending them and dropping them.</summary>
/// <remarks>
/// The client changes its list of quests only as it is told, so every request is answered,
/// and a refusal leaves the list as it was.
/// </remarks>
public sealed partial class QuestHandlers(
    QuestCatalog catalog,
    IQuestStore store,
    ClientClock clock,
    TimeProvider time,
    ILogger<QuestHandlers> logger)
{
    /// <summary>Gives each character of a connection entering a lobby the quests due to it, and sends it all it has.</summary>
    /// <remarks>
    /// Every entry sends the whole list, in place of what the client held, so that a new day's
    /// quests, or those of a level just reached, are there without logging in again. A quest
    /// the host has taken out of the file since is kept and not sent.
    /// </remarks>
    public async ValueTask EnteredLobbyAsync(ClientSession session, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);

        if (catalog.Count == 0)
        {
            return;
        }

        for (var slot = 0; slot < session.SelectedCharacterIds.Count; slot++)
        {
            var characterId = session.SelectedCharacterIds[slot];
            if (await store.GiveDueAsync(characterId, catalog, clock, time.GetUtcNow(), cancellationToken).ConfigureAwait(false) is not { } character)
            {
                continue;
            }

            foreach (var unknown in character.Quests.Where(quest => quest.State == QuestState.Active && catalog.Find(quest.QuestId) is null))
            {
                LogUnknownQuest(logger, session.Id, characterId, unknown.QuestId);
            }

            session.Send(ClientQuests.ListOf((byte)slot, catalog, character));
        }
    }

    /// <summary>Drops a quest of a character the connection plays, as its client asks, and answers.</summary>
    public async ValueTask AbandonAsync(ClientSession session, QqAbandon request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);

        var slot = request.CharacterSlot;
        var dropped = slot < session.SelectedCharacterIds.Count
            && await store.DropAsync(session.SelectedCharacterIds[slot], request.QuestId, catalog, clock, time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        if (dropped)
        {
            LogDropped(logger, session.Id, session.SelectedCharacterIds[slot], request.QuestId);
        }
        else
        {
            LogDropRefused(logger, session.Id, request.QuestId, slot);
        }

        session.Send(new QrAbandon(slot, request.QuestId, dropped ? QuestAbandonStatus.Dropped : QuestAbandonStatus.Refused));
    }

    /// <summary>Answers a claim for a quest's reward. None is given yet, so every claim is refused and the quest stays.</summary>
    public ValueTask ClaimAsync(ClientSession session, QqReward request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);

        session.Send(new QrReward(request.CharacterSlot, request.QuestId, QuestRewardStatus.Failed, Choice: null));
        return ValueTask.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Connection {ConnectionId}: character {CharacterId} has quest {QuestId}, which is not among those the server offers; not sent")]
    private static partial void LogUnknownQuest(ILogger logger, long connectionId, uint characterId, uint questId);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Connection {ConnectionId}: character {CharacterId} dropped quest {QuestId}")]
    private static partial void LogDropped(ILogger logger, long connectionId, uint characterId, uint questId);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Connection {ConnectionId} asked to drop quest {QuestId} of the character in slot {Slot}, which it cannot; refused")]
    private static partial void LogDropRefused(ILogger logger, long connectionId, uint questId, byte slot);
}
