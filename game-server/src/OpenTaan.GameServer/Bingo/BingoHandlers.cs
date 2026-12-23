using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol.Bingo;

namespace OpenTaan.GameServer.Bingo;

/// <summary>The bingo cards of the characters a connection plays.</summary>
public sealed partial class BingoHandlers(BingoCatalog catalog, IBingoStore store, ILogger<BingoHandlers> logger)
{
    /// <summary>Sends a connection entering a lobby the cards of each of its characters.</summary>
    /// <remarks>
    /// The client starts each character with no cards once it logs in, and drops one only when
    /// it is told it is gone, so a character with none is sent nothing. A card that is not in
    /// the catalog, as when the file of them changed since it was bought, is kept and not sent.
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
            var owned = await store.ReadCardsAsync(characterId, cancellationToken).ConfigureAwait(false);
            var cards = new List<BingoCard>(owned.Count);
            var details = new List<BingoCardDetail>(owned.Count);
            foreach (var card in owned)
            {
                if (catalog.Find(card.CardDefId) is not { } definition)
                {
                    LogUnknownCard(logger, session.Id, characterId, card.CardId, card.CardDefId);
                    continue;
                }

                cards.Add(ClientBingo.CardOf(card));
                details.Add(ClientBingo.DetailOf(card, definition));
            }

            if (cards.Count > 0)
            {
                session.Send(new PcSetBingoCardList((byte)slot, cards, details));
            }
        }
    }

    /// <summary>Throws away a card of a character the connection plays, as its client asks, and answers.</summary>
    /// <remarks>
    /// The client sends no other bingo request until an answer comes, so every request is
    /// answered. It also asks on its own once it is given a card's reward, and drops the card
    /// only once it is told it is gone; the reward has taken the card by then, so that request
    /// is told so though there is nothing left to throw away.
    /// </remarks>
    public async ValueTask DeleteAsync(ClientSession session, PqDeleteBingoCard request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);

        var gone = await IsGoneAsync(session, request, cancellationToken).ConfigureAwait(false);
        session.Send(new PrDeleteBingoCard(request.CharacterSlot, gone ? request.CardId : null));
    }

    private async ValueTask<bool> IsGoneAsync(ClientSession session, PqDeleteBingoCard request, CancellationToken cancellationToken)
    {
        var slot = request.CharacterSlot;
        if (slot >= session.SelectedCharacterIds.Count)
        {
            LogNotHeld(logger, session.Id, slot);
            return false;
        }

        var characterId = session.SelectedCharacterIds[slot];
        if (await store.DeleteCardAsync(characterId, request.CardId, cancellationToken).ConfigureAwait(false))
        {
            LogDeleted(logger, session.Id, characterId, request.CardId);
            return true;
        }

        if (!request.AfterReward)
        {
            LogNotOwned(logger, session.Id, characterId, request.CardId);
        }

        return request.AfterReward;
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Connection {ConnectionId}: character {CharacterId} has bingo card {CardId}, which is card {CardDefId} of the client's and not among the server's; not sent")]
    private static partial void LogUnknownCard(ILogger logger, long connectionId, uint characterId, uint cardId, uint cardDefId);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Connection {ConnectionId} asked to throw away a bingo card of the character in slot {Slot}, where it plays none; refused")]
    private static partial void LogNotHeld(ILogger logger, long connectionId, byte slot);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Connection {ConnectionId} asked to throw away bingo card {CardId}, which character {CharacterId} does not have; refused")]
    private static partial void LogNotOwned(ILogger logger, long connectionId, uint characterId, uint cardId);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Connection {ConnectionId}: character {CharacterId} threw away bingo card {CardId}")]
    private static partial void LogDeleted(ILogger logger, long connectionId, uint characterId, uint cardId);
}
