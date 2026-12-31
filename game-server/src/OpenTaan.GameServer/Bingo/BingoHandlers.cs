using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Inventories;
using OpenTaan.GameServer.Matches;
using OpenTaan.GameServer.Quests;
using OpenTaan.GameServer.Rooms;
using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol.Bingo;
using OpenTaan.Protocol.Characters;
using OpenTaan.Protocol.Items;

namespace OpenTaan.GameServer.Bingo;

/// <summary>The bingo cards of the characters a connection plays: sending them, filling them, giving their rewards and throwing them away.</summary>
/// <remarks>
/// The client sends no other bingo request until an answer comes, so every request is
/// answered. It takes what it holds only from the inventories and balances it is sent, and
/// counts its materials again on the answer, so those go first. A refusal frees it to ask
/// again, and shows the player nothing.
/// </remarks>
public sealed partial class BingoHandlers(
    BingoCatalog catalog,
    IBingoStore store,
    ICharacterStore characters,
    ItemTable itemTable,
    ItemAbilities abilities,
    RoomDirectory rooms,
    QuestHandlers quests,
    MatchPayouts payouts,
    ClientClock clock,
    TimeProvider time,
    ILogger<BingoHandlers> logger)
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
    /// The client also asks on its own once it is given a card's reward, and drops the card only
    /// once it is told it is gone; the reward has taken the card by then, so that request is
    /// told so though there is nothing left to throw away.
    /// </remarks>
    public async ValueTask DeleteAsync(ClientSession session, PqDeleteBingoCard request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);

        var gone = await IsGoneAsync(session, request, cancellationToken).ConfigureAwait(false);
        session.Send(new PrDeleteBingoCard(request.CharacterSlot, gone ? request.CardId : null));
    }

    /// <summary>Fills a cell of a card of a character the connection plays, as its client asks, and answers with the card as it is then.</summary>
    /// <remarks>
    /// The player picks what to fill a cell with, and the client picks the cell, at random among
    /// the empty ones that take it. The server takes the client's pick of both, once it has
    /// checked that the cell is one of the card's, is empty and takes that item.
    /// </remarks>
    public async ValueTask FillAsync(ClientSession session, PqFillBingoCell request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);

        var slot = request.CharacterSlot;
        var filled = await FillCellAsync(session, request, cancellationToken).ConfigureAwait(false);
        if (filled is not { } made)
        {
            LogFillRefused(logger, session.Id, request.CardId, request.Position, slot, request.MaterialItemId);
            session.Send(new PrFillBingoCell(slot, Position: 0, Card: null));
            return;
        }

        SendInventories(session, slot, made.Fill.Items, made.Fill.Changed);
        session.Send(new PrFillBingoCell(slot, request.Position, ClientBingo.DetailOf(made.Fill.Card, made.Definition)));
    }

    /// <summary>Gives a character the connection plays the reward of a card it completed, as its client asks, and answers.</summary>
    /// <remarks>
    /// The reward takes the card with it, so a client that stops before it asks for the card to
    /// be thrown away cannot be given it again. An item that does not fit is not given and the
    /// card stays, to be claimed once there is room.
    /// </remarks>
    public async ValueTask ClaimAsync(ClientSession session, PqRewardBingoCard request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);

        var slot = request.CharacterSlot;
        var given = await ClaimRewardAsync(session, request, cancellationToken).ConfigureAwait(false);
        session.Send(new PrRewardBingoCard(slot, request.CardId, given is null ? null : ClientBingo.RewardOf(given.Value.Reward)));

        // After the answer: the card is gone by now, whatever becomes of the quests.
        if (given is { Claim: { Progress: { } progress, LevelBefore: var levelBefore } } && progress.Level != levelBefore)
        {
            await quests.LevelRoseAsync(session, slot, session.SelectedCharacterIds[slot], levelBefore, cancellationToken).ConfigureAwait(false);
        }
    }

    private async ValueTask<(BingoFill Fill, BingoCardDefinition Definition)?> FillCellAsync(
        ClientSession session, PqFillBingoCell request, CancellationToken cancellationToken)
    {
        var slot = request.CharacterSlot;
        if (await FindAsync(session, slot, request.CardId, cancellationToken).ConfigureAwait(false) is not var (characterId, _, definition)
            || definition.Cells.FirstOrDefault(cell => cell.Position + 1 == request.Position) is not { } cell
            || cell.Kind == BingoCellKind.Free
            || cell.MaterialItemId != request.MaterialItemId
            || ClientBingo.UidOf(request.CardId, request.Position) != request.CellUid
            || InventoryTypeIds.Find(request.InventoryTypeId) is not { } inventory
            || inventory.CharacterSlot != slot)
        {
            return null;
        }

        var material = new BingoMaterial(request.MaterialUid, inventory.Kind, request.MaterialItemId);
        return await store.FillCellAsync(characterId, request.CardId, cell, material, time.GetUtcNow(), cancellationToken).ConfigureAwait(false) is { } fill
            ? (fill, definition)
            : null;
    }

    // The reward given, once what it changed is sent, or null when none is.
    private async ValueTask<(BingoRewardDefinition Reward, BingoClaim Claim)?> ClaimRewardAsync(ClientSession session, PqRewardBingoCard request, CancellationToken cancellationToken)
    {
        var slot = request.CharacterSlot;
        if (await FindAsync(session, slot, request.CardId, cancellationToken).ConfigureAwait(false) is not var (characterId, card, definition))
        {
            LogClaimRefused(logger, session.Id, request.CardId, slot, BingoClaimOutcome.NoSuchCard);
            return null;
        }

        var claim = await payouts.InProgressOrderAsync(
            () => ClaimInTurnAsync(session, slot, characterId, card, definition, cancellationToken), cancellationToken).ConfigureAwait(false);
        if (claim.Outcome != BingoClaimOutcome.Claimed)
        {
            LogClaimRefused(logger, session.Id, request.CardId, slot, claim.Outcome);
            return null;
        }

        LogClaimed(logger, session.Id, characterId, card.CardId, card.Reward.Kind, card.Reward.ItemIdOrAmount);
        return (card.Reward, claim);
    }

    // Kept and told in the order of every payment, so that the client is never left with an
    // older total than a match's.
    private async ValueTask<BingoClaim> ClaimInTurnAsync(ClientSession session, byte slot, uint characterId, StoredBingoCard card,
        BingoCardDefinition definition, CancellationToken cancellationToken)
    {
        if (await characters.FindByIdAsync(characterId, cancellationToken).ConfigureAwait(false) is not { } character)
        {
            return BingoClaim.Refused(BingoClaimOutcome.NoSuchCard);
        }

        var now = time.GetUtcNow();
        var claim = await store.ClaimAsync(characterId, card.CardId, definition, GrantsOf(card.Reward, now), now, cancellationToken).ConfigureAwait(false);
        SendInventories(session, slot, claim.Items, claim.Changed);
        if (claim.Progress is { } progress)
        {
            SendProgress(session, slot, card.Reward.Kind, progress);
            rooms.KeepProgress(session, character.WithProgress(progress), claim.LevelBefore);
        }

        return claim;
    }

    // A card of the character in a slot, and what the client's table says of it, or null when
    // the connection plays none there, it does not own the card, or the server has no such card.
    private async ValueTask<(uint CharacterId, StoredBingoCard Card, BingoCardDefinition Definition)?> FindAsync(
        ClientSession session, byte slot, uint cardId, CancellationToken cancellationToken)
    {
        if (slot >= session.SelectedCharacterIds.Count)
        {
            return null;
        }

        var characterId = session.SelectedCharacterIds[slot];
        var owned = await store.ReadCardsAsync(characterId, cancellationToken).ConfigureAwait(false);
        return owned.FirstOrDefault(card => card.CardId == cardId) is { } card && catalog.Find(card.CardDefId) is { } definition
            ? (characterId, card, definition)
            : null;
    }

    // The item a reward gives, where it goes, or nothing for gold and experience.
    private ItemGrant[] GrantsOf(BingoRewardDefinition reward, DateTimeOffset now)
    {
        if (reward.Kind != BingoRewardKind.Item)
        {
            return [];
        }

        DateTimeOffset? expiresAt = reward.Days is { } days ? now.AddDays(days)
            : reward.Expires is { } expires ? clock.InstantOf(expires)
            : null;
        return
        [
            new ItemGrant(
                reward.ItemIdOrAmount,
                checked((ushort)reward.Quantity),
                Days: null,
                WornAs: null,
                VariantOf(reward.Variant1),
                VariantOf(reward.Variant2),
                VariantOf(reward.Variant3),
                itemTable.Find(reward.ItemIdOrAmount)?.Type == ItemType.BingoMaterial ? InventoryKind.Bingo : InventoryKind.Items,

                // A card already paid for gives its reward, however long the table makes it last.
                expiresAt >= InventoryRules.LastExpiry ? InventoryRules.LastExpiry.AddSeconds(-1) : expiresAt,
                abilities.Roll(reward.ItemIdOrAmount)),
        ];

        // The client's table sets every bit of a variant it does not give, which an item has no room for.
        static ushort VariantOf(uint variant) => variant > ushort.MaxValue ? (ushort)0 : (ushort)variant;
    }

    private static void SendProgress(ClientSession session, byte slot, BingoRewardKind kind, CharacterProgress progress)
    {
        if (kind == BingoRewardKind.Gold)
        {
            session.Send(PcUpdateMoney.GoldOf(slot, progress.Gold));
            return;
        }

        var bar = LevelTable.BarAt(progress.Level)!.Value;
        session.Send(new PcUpdateExp(slot, progress.Level, progress.Experience, bar.Floor, bar.Ceiling));
    }

    private void SendInventories(ClientSession session, byte slot, IReadOnlyList<StoredItem> items, IReadOnlySet<InventoryKind> changed)
    {
        foreach (var update in ClientInventory.UpdatesOf(slot, items, changed, clock))
        {
            session.Send(update);
        }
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

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Connection {ConnectionId} asked to fill cell {Position} of bingo card {CardId} of the character in slot {Slot} with item {ItemId}, which it cannot; refused")]
    private static partial void LogFillRefused(ILogger logger, long connectionId, uint cardId, byte position, byte slot, uint itemId);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Connection {ConnectionId} asked for the reward of bingo card {CardId} of the character in slot {Slot}; refused: {Outcome}")]
    private static partial void LogClaimRefused(ILogger logger, long connectionId, uint cardId, byte slot, BingoClaimOutcome outcome);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Connection {ConnectionId}: character {CharacterId} was given the reward of bingo card {CardId}: {Kind} {ItemIdOrAmount}")]
    private static partial void LogClaimed(ILogger logger, long connectionId, uint characterId, uint cardId, BingoRewardKind kind, uint itemIdOrAmount);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Connection {ConnectionId}: character {CharacterId} threw away bingo card {CardId}")]
    private static partial void LogDeleted(ILogger logger, long connectionId, uint characterId, uint cardId);
}
