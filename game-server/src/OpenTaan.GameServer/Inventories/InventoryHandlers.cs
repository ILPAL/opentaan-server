using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Matches;
using OpenTaan.GameServer.Rooms;
using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol.Items;

namespace OpenTaan.GameServer.Inventories;

/// <summary>What a selected character's inventories hold, as their owner's client asks about them, changes them and uses them.</summary>
/// <remarks>
/// When an item worn changes, or the character's name, everyone who sees the character is
/// shown it as it is now.
/// </remarks>
public sealed partial class InventoryHandlers(
    IInventoryStore store,
    ICharacterStore characters,
    ItemTable itemTable,
    MatchPayouts payouts,
    RoomDirectory rooms,
    ClientClock clock,
    TimeProvider time,
    ILogger<InventoryHandlers> logger)
{
    // The answer to a move that moved nothing. It names no inventory, so the client plays
    // no sound for it, as for a move it refuses itself.
    private static readonly PrMoveInventoryItem NothingMoved = new(0, 0);

    /// <summary>
    /// Takes away every item of the character in the request's slot that has expired, and
    /// tells its client which went, then sends each inventory they went from as it is now.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The client looks for expired items, on its own clock, when it opens its player's
    /// information, and asks about each inventory it finds one in, the equipment first. It
    /// keeps only the last answer for each character, and tells the player of the items
    /// in it. So the first request takes every expired item the character has, in either
    /// inventory, and the answer names them all; one that finds none goes unanswered,
    /// because an empty answer could take the place of the list before the player is shown
    /// it. The client waits for no answer.
    /// </para>
    /// <para>
    /// The client does not check the slot of an answer. A request for a slot the
    /// connection holds no character in, or for an inventory not that character's, can
    /// only come from a modified client and is not answered.
    /// </para>
    /// </remarks>
    public async ValueTask UpdateExpiredInventoryAsync(ClientSession session, PqUpdateExpiredInventory request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);

        var slot = request.CharacterSlot;
        if (slot >= session.SelectedCharacterIds.Count
            || InventoryTypeIds.Find(request.InventoryTypeId) is not { } inventory
            || inventory.CharacterSlot != slot
            || !ClientInventory.ClientChanges(inventory.Kind))
        {
            LogNotHeld(logger, session.Id, slot, request.InventoryTypeId);
            return;
        }

        var characterId = session.SelectedCharacterIds[slot];
        var expiry = await store.RemoveExpiredAsync(characterId, time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        if (expiry.Removed.Count == 0)
        {
            return;
        }

        LogExpired(logger, session.Id, expiry.Removed.Count, characterId);
        session.Send(new PcExpiredItem(slot,
            [.. expiry.Removed.Select(item => new ExpiredItem(item.Details.ItemId, clock.ExpiryOf(item.Details.ExpiresAt)))]));
        await ShowAsync(session, slot, characterId, expiry.Items, expiry.Changed, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Moves an item of a character the connection plays, as its client asks, and answers.</summary>
    /// <remarks>
    /// <para>
    /// The client moves an item when the player drags it, or clicks it to put it on or take
    /// it off, to the place it picks; the item there, if any, takes the moved item's place.
    /// The client lets no item end in an equipment part it is not made to be worn as, neither
    /// of the two when they swap, so a request that would is refused; see
    /// <see cref="ItemTable.IsWornAs"/>. The move is made only if the items are where the
    /// client shows them.
    /// </para>
    /// <para>
    /// The request names the inventories by their type ids, which say whose they are, and
    /// the account of the character whose they are. Until the answer comes, the client sends
    /// no other move or drop, so every request is answered, after the inventories that
    /// change. The answer only plays a sound: one that moved nothing names no inventory
    /// and plays none.
    /// </para>
    /// </remarks>
    public async ValueTask MoveAsync(ClientSession session, PqMoveInventoryItem request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);

        var moved = await MoveItemAsync(session, request, cancellationToken).ConfigureAwait(false);
        session.Send(moved ? new PrMoveInventoryItem(request.FromInventoryTypeId, request.ToInventoryTypeId) : NothingMoved);
    }

    /// <summary>Throws away a whole stack of a character the connection plays, as its client asks, and answers.</summary>
    /// <remarks>
    /// The client asks once the player confirms it, naming no number of the items, and sends
    /// no other move or drop until the answer comes; so every request is answered, after the
    /// inventory that changes. The answer only plays a sound, which it does however the
    /// request went: it is the only one the client takes.
    /// </remarks>
    public async ValueTask DropAsync(ClientSession session, PqDropInventoryItem request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);

        await DropItemAsync(session, request, cancellationToken).ConfigureAwait(false);
        session.Send(new PrDropInventoryItem());
    }

    /// <summary>Uses an item of a character the connection plays, as its client asks, and answers.</summary>
    /// <remarks>
    /// <para>
    /// The client asks to use only the items its game data says are used. This server knows
    /// two kinds of them: one renames the character, and the client asks for the new name,
    /// checks it, and sends it with the item; the other gives the character soul points.
    /// Using either takes one of the stack. Which item is which, and how many points it
    /// gives, comes from <see cref="ItemTable"/>; with none, every item is refused.
    /// </para>
    /// <para>
    /// The client shows a message for every answer, and the item used comes in the inventory
    /// sent before it. On a rename it takes the answer's text as the name of the character
    /// in the answer's slot. The character's new name is shown to everyone who sees it
    /// in the lobby or the room; friends' lists, and letters sent before, keep the name they
    /// were sent until they are sent again.
    /// </para>
    /// <para>
    /// On soul points the client adds the item's number of them, as its own game data has it,
    /// to the number it shows, so it is not sent the new one. What a match pays does send it,
    /// so the two keep one order: otherwise the client could count the item twice, or not
    /// at all.
    /// </para>
    /// </remarks>
    public async ValueTask UseAsync(ClientSession session, PqUseInventoryItem request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);

        await payouts.InProgressOrderAsync(async () =>
        {
            var result = await UseItemAsync(session, request, cancellationToken).ConfigureAwait(false);
            var renamed = result == UseItemResult.Used && itemTable.Find(request.ItemId)?.Type == ItemType.Rename;
            session.Send(new PrUseInventoryItem(request.CharacterSlot, request.ItemId, result, renamed ? request.Text : string.Empty));
            return result;
        }, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask<UseItemResult> UseItemAsync(ClientSession session, PqUseInventoryItem request, CancellationToken cancellationToken)
    {
        var slot = request.CharacterSlot;
        if (slot >= session.SelectedCharacterIds.Count
            || InventoryTypeIds.Find(request.InventoryTypeId) is not { } inventory
            || inventory.CharacterSlot != slot
            || !ClientInventory.ClientChanges(inventory.Kind))
        {
            LogUseNotHeld(logger, session.Id, slot, request.InventoryTypeId);
            return UseItemResult.Failed;
        }

        var used = new UsedItem(request.ItemUid, inventory.Kind, request.ItemId);
        switch (itemTable.Find(request.ItemId))
        {
            case { Type: ItemType.Rename }:
                return await RenameAsync(session, slot, used, request.Text, cancellationToken).ConfigureAwait(false);
            case { Type: ItemType.SoulPoints, SoulPoints: { } points }:
                return await AddSoulPointsAsync(session, slot, used, points, cancellationToken).ConfigureAwait(false);
            default:
                LogNotUsable(logger, session.Id, request.ItemId);
                return UseItemResult.Failed;
        }
    }

    // Gives the character in slot the soul points of an item it uses.
    private async ValueTask<UseItemResult> AddSoulPointsAsync(ClientSession session, byte slot, UsedItem used, uint points,
        CancellationToken cancellationToken)
    {
        var characterId = session.SelectedCharacterIds[slot];
        var added = await store.AddSoulPointsAsync(characterId, used, points, time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        switch (added.Outcome)
        {
            case SoulPointsOutcome.Added:
                break;
            case SoulPointsOutcome.Full:
                LogSoulPointsFull(logger, session.Id, characterId, points);
                return UseItemResult.SoulPointsFull;
            default:
                LogNotUsed(logger, session.Id, used.ItemUid, characterId, added.Outcome);
                return UseItemResult.Failed;
        }

        LogSoulPointsAdded(logger, session.Id, characterId, points, used.ItemUid);
        SendInventories(session, slot, added.Items, added.Changed);
        return UseItemResult.Used;
    }

    // Renames the character in slot with an item it uses, and shows everyone who sees it.
    private async ValueTask<UseItemResult> RenameAsync(ClientSession session, byte slot, UsedItem used, string name,
        CancellationToken cancellationToken)
    {
        if (!CharacterNames.IsValid(name))
        {
            LogNameRefused(logger, session.Id);
            return UseItemResult.Failed;
        }

        var characterId = session.SelectedCharacterIds[slot];
        var rename = await store.RenameAsync(characterId, used, name, time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        switch (rename.Outcome)
        {
            case RenameOutcome.Renamed:
                break;
            case RenameOutcome.NameTaken:
                LogNameTaken(logger, session.Id, characterId);
                return UseItemResult.NameTaken;
            default:
                LogNotUsed(logger, session.Id, used.ItemUid, characterId, rename.Outcome);
                return UseItemResult.Failed;
        }

        LogRenamed(logger, session.Id, characterId, used.ItemUid);
        session.Rename(characterId, name);
        SendInventories(session, slot, rename.Items, rename.Changed);
        await ShowLookAsync(session, characterId, cancellationToken).ConfigureAwait(false);
        return UseItemResult.Used;
    }

    private async ValueTask<bool> MoveItemAsync(ClientSession session, PqMoveInventoryItem request, CancellationToken cancellationToken)
    {
        // Each slot is played on an account of its own, so two places of the account named
        // are of one character.
        if (PlaceOf(session, request.AccountId, request.FromInventoryTypeId, request.FromPosition) is not { } from
            || PlaceOf(session, request.AccountId, request.ToInventoryTypeId, request.ToPosition) is not { } to)
        {
            LogMoveNotHeld(logger, session.Id, request.AccountId, request.FromInventoryTypeId, request.ToInventoryTypeId);
            return false;
        }

        // The store moves nothing unless the two items are those the request names.
        var characterId = session.SelectedCharacterIds[from.Slot];
        if (!MayEndAt(to.Place, request.ItemId) || (request.ToItemId != 0 && !MayEndAt(from.Place, request.ToItemId)))
        {
            LogWrongPart(logger, session.Id, request.ItemId, request.ToItemId, characterId, from.Place, to.Place);
            return false;
        }

        var item = new SeenItem(request.ItemUid, from.Place, request.ItemId);
        var change = await store.MoveAsync(characterId, item, to.Place, request.ToItemId, cancellationToken).ConfigureAwait(false);
        if (change.Outcome != ChangeOutcome.Done)
        {
            LogNotAsSeen(logger, session.Id, request.ItemUid, characterId, change.Outcome);
            return false;
        }

        LogMoved(logger, session.Id, request.ItemUid, characterId, from.Place, to.Place);
        await ShowAsync(session, from.Slot, characterId, change.Items, change.Changed, cancellationToken).ConfigureAwait(false);
        return true;
    }

    // Any item may lie on the items page, but only one made for a part may be worn as it.
    private bool MayEndAt(ItemPlace place, uint itemId) =>
        place.Kind != InventoryKind.Equipment || itemTable.IsWornAs(itemId, place.Position);

    private async ValueTask DropItemAsync(ClientSession session, PqDropInventoryItem request, CancellationToken cancellationToken)
    {
        if (PlaceOf(session, request.AccountId, request.InventoryTypeId, request.Position) is not { } held)
        {
            LogDropNotHeld(logger, session.Id, request.AccountId, request.InventoryTypeId);
            return;
        }

        var characterId = session.SelectedCharacterIds[held.Slot];
        var item = new SeenItem(request.ItemUid, held.Place, request.ItemId);
        var change = await store.DropAsync(characterId, item, cancellationToken).ConfigureAwait(false);
        if (change.Outcome != ChangeOutcome.Done)
        {
            LogNotAsSeen(logger, session.Id, request.ItemUid, characterId, change.Outcome);
            return;
        }

        LogDropped(logger, session.Id, request.ItemUid, request.ItemId, characterId);
        await ShowAsync(session, held.Slot, characterId, change.Items, change.Changed, cancellationToken).ConfigureAwait(false);
    }

    // The slot and place an inventory's type id and a position in it name, when the
    // inventory holds items and is of a character the connection plays on the account
    // named; otherwise null.
    private static (byte Slot, ItemPlace Place)? PlaceOf(ClientSession session, uint accountId, uint inventoryTypeId, byte position)
    {
        if (InventoryTypeIds.Find(inventoryTypeId) is not { } inventory
            || inventory.CharacterSlot >= session.SelectedCharacterIds.Count
            || session.Accounts[inventory.CharacterSlot].AccountId != accountId
            || !ClientInventory.ClientChanges(inventory.Kind)
            || position >= InventoryCapacity.Of(inventory.Kind))
        {
            return null;
        }

        return ((byte)inventory.CharacterSlot, new ItemPlace(inventory.Kind, position));
    }

    // Sends the character's client each inventory that changed, as it is now among items,
    // then, if what it wears changed, shows everyone who sees it how it looks.
    private async ValueTask ShowAsync(ClientSession session, byte slot, uint characterId, IReadOnlyList<StoredItem> items,
        IReadOnlySet<InventoryKind> changed, CancellationToken cancellationToken)
    {
        SendInventories(session, slot, items, changed);
        if (changed.Contains(InventoryKind.Equipment))
        {
            await ShowLookAsync(session, characterId, cancellationToken).ConfigureAwait(false);
        }
    }

    private void SendInventories(ClientSession session, byte slot, IReadOnlyList<StoredItem> items, IReadOnlySet<InventoryKind> changed)
    {
        foreach (var update in ClientInventory.UpdatesOf(slot, items, changed, clock))
        {
            session.Send(update);
        }
    }

    // Shows everyone who sees the character, in the lobby or a room, the character as it is kept now.
    private async ValueTask ShowLookAsync(ClientSession session, uint characterId, CancellationToken cancellationToken)
    {
        if (await characters.FindByIdAsync(characterId, cancellationToken).ConfigureAwait(false) is { } character)
        {
            rooms.Refresh(session, character);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Connection {ConnectionId} asked about expired items of inventory {InventoryTypeId} in slot {Slot}, which is not one it holds; not answered")]
    private static partial void LogNotHeld(ILogger logger, long connectionId, byte slot, uint inventoryTypeId);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Connection {ConnectionId}: {Count} item(s) of character {CharacterId} expired and were taken away")]
    private static partial void LogExpired(ILogger logger, long connectionId, int count, uint characterId);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Connection {ConnectionId} asked to move an item of account {AccountId} from inventory {FromInventoryTypeId} to {ToInventoryTypeId}, not both of one character it plays on that account; refused")]
    private static partial void LogMoveNotHeld(ILogger logger, long connectionId, uint accountId, uint fromInventoryTypeId, uint toInventoryTypeId);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Connection {ConnectionId} asked to move item {ItemId}, or item {ToItemId} in exchange, of character {CharacterId} from {From} to {To}, a part the item table does not make it for; refused")]
    private static partial void LogWrongPart(ILogger logger, long connectionId, uint itemId, uint toItemId, uint characterId, ItemPlace from, ItemPlace to);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Connection {ConnectionId} asked to drop an item of account {AccountId} from inventory {InventoryTypeId}, not one of a character it plays on that account; refused")]
    private static partial void LogDropNotHeld(ILogger logger, long connectionId, uint accountId, uint inventoryTypeId);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Connection {ConnectionId} named item {ItemUid} of character {CharacterId} where or as what it is not ({Outcome}); refused")]
    private static partial void LogNotAsSeen(ILogger logger, long connectionId, ulong itemUid, uint characterId, ChangeOutcome outcome);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Connection {ConnectionId} asked to use an item of inventory {InventoryTypeId} in slot {Slot}, which is not one it holds; refused")]
    private static partial void LogUseNotHeld(ILogger logger, long connectionId, byte slot, uint inventoryTypeId);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Connection {ConnectionId} asked to use item {ItemId}, which the table of the client's items does not say is used; refused")]
    private static partial void LogNotUsable(ILogger logger, long connectionId, uint itemId);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Connection {ConnectionId} asked to rename a character to a name the client's rules refuse; refused")]
    private static partial void LogNameRefused(ILogger logger, long connectionId);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Connection {ConnectionId} asked to rename character {CharacterId} to a name it or another character has; refused")]
    private static partial void LogNameTaken(ILogger logger, long connectionId, uint characterId);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Connection {ConnectionId} could not use item {ItemUid} of character {CharacterId} ({Outcome}); refused")]
    private static partial void LogNotUsed(ILogger logger, long connectionId, ulong itemUid, uint characterId, Enum outcome);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Connection {ConnectionId} asked to give character {CharacterId} {Points} more soul points, past the most an item may bring it to; refused")]
    private static partial void LogSoulPointsFull(ILogger logger, long connectionId, uint characterId, uint points);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Connection {ConnectionId} gave character {CharacterId} {Points} soul points with item {ItemUid}")]
    private static partial void LogSoulPointsAdded(ILogger logger, long connectionId, uint characterId, uint points, ulong itemUid);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Connection {ConnectionId} renamed character {CharacterId} with item {ItemUid}")]
    private static partial void LogRenamed(ILogger logger, long connectionId, uint characterId, ulong itemUid);

    [LoggerMessage(Level = LogLevel.Debug,
        Message = "Connection {ConnectionId}: item {ItemUid} of character {CharacterId} moved from {From} to {To}")]
    private static partial void LogMoved(ILogger logger, long connectionId, ulong itemUid, uint characterId, ItemPlace from, ItemPlace to);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Connection {ConnectionId}: item {ItemUid} ({ItemId}) of character {CharacterId} was thrown away")]
    private static partial void LogDropped(ILogger logger, long connectionId, ulong itemUid, uint itemId, uint characterId);
}
