using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Rooms;
using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol.Items;

namespace OpenTaan.GameServer.Inventories;

/// <summary>What a selected character's inventories hold, as their owner's client asks about them.</summary>
public sealed partial class InventoryHandlers(
    IInventoryStore store,
    ICharacterStore characters,
    RoomDirectory rooms,
    ClientClock clock,
    TimeProvider time,
    ILogger<InventoryHandlers> logger)
{
    // The inventories whose items can expire: the client asks about no others.
    private static readonly InventoryKind[] Expiring = [InventoryKind.Equipment, InventoryKind.Items];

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
    /// <para>
    /// When an item worn goes, everyone who sees the character is shown how it looks now.
    /// </para>
    /// </remarks>
    public async ValueTask UpdateExpiredInventoryAsync(ClientSession session, PqUpdateExpiredInventory request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);

        var slot = request.CharacterSlot;
        if (slot >= session.SelectedCharacterIds.Count
            || !Expiring.Any(kind => InventoryTypeIds.Of(slot, kind) == request.InventoryTypeId))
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
        foreach (var kind in Expiring.Where(expiry.Changed.Contains))
        {
            session.Send(new PcUpdateInventory(slot, ClientInventory.Of(slot, kind, expiry.Items, clock)));
        }

        if (expiry.Changed.Contains(InventoryKind.Equipment)
            && await characters.FindByIdAsync(characterId, cancellationToken).ConfigureAwait(false) is { } character)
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
}
