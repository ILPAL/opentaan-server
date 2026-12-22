using OpenTaan.GameServer.Inventories;
using OpenTaan.Protocol.Characters;

namespace OpenTaan.GameServer.Characters;

public sealed partial class InMemoryCharacterStore : IInventoryStore
{
    private readonly Dictionary<uint, List<StoredItem>> _items = [];
    private ulong _nextItemUid = 1;

    public ValueTask<IReadOnlyList<StoredItem>> ReadItemsAsync(uint characterId, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            return ValueTask.FromResult<IReadOnlyList<StoredItem>>(ItemsOf(characterId));
        }
    }

    public ValueTask<GrantResult> GrantAsync(uint characterId, IReadOnlyList<ItemGrant> grants, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            if (!_characters.ContainsKey(characterId))
            {
                return ValueTask.FromResult(GrantResult.Refused(GrantOutcome.NoSuchCharacter));
            }

            return ValueTask.FromResult(GiveLocked(characterId, grants, now) is { } placement
                ? new GrantResult(GrantOutcome.Granted, ItemsOf(characterId), placement.Changed)
                : GrantResult.Refused(GrantOutcome.InventoryFull));
        }
    }

    // Gives an existing character grants, or nothing when they do not all fit, and returns
    // where they went.
    private Placement? GiveLocked(uint characterId, IReadOnlyList<ItemGrant> grants, DateTimeOffset now)
    {
        var owned = ItemsOf(characterId);
        if (InventoryRules.Place(owned, grants, now) is not { } placement)
        {
            return null;
        }

        Apply(characterId, owned, placement);
        return placement;
    }

    public ValueTask<InventoryChange> MoveAsync(uint characterId, SeenItem item, ItemPlace destination, uint destinationItemId,
        CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            if (!_characters.ContainsKey(characterId))
            {
                return ValueTask.FromResult(InventoryChange.Refused(ChangeOutcome.NoSuchCharacter));
            }

            var owned = ItemsOf(characterId);
            if (InventoryRules.Move(owned, item, destination, destinationItemId) is not { } placement)
            {
                return ValueTask.FromResult(InventoryChange.Refused(ChangeOutcome.NotAsSeen));
            }

            Apply(characterId, owned, placement);
            return ValueTask.FromResult(new InventoryChange(ChangeOutcome.Done, ItemsOf(characterId), placement.Changed));
        }
    }

    public ValueTask<InventoryChange> DropAsync(uint characterId, SeenItem item, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            if (!_characters.ContainsKey(characterId))
            {
                return ValueTask.FromResult(InventoryChange.Refused(ChangeOutcome.NoSuchCharacter));
            }

            var owned = ItemsOf(characterId);
            if (InventoryRules.Drop(owned, item) is not { } dropped)
            {
                return ValueTask.FromResult(InventoryChange.Refused(ChangeOutcome.NotAsSeen));
            }

            _items[characterId] = [.. owned.Where(stored => stored.ItemUid != dropped.ItemUid)];
            return ValueTask.FromResult(new InventoryChange(
                ChangeOutcome.Done, ItemsOf(characterId), new HashSet<InventoryKind> { dropped.Place.Kind }));
        }
    }

    // Makes the changes of placement to owned, the items of an existing character.
    private void Apply(uint characterId, StoredItem[] owned, Placement placement)
    {
        var moves = placement.Moved.ToDictionary(move => move.ItemUid, move => move.To);
        var merges = placement.Merged.ToDictionary(merge => merge.ItemUid, merge => merge.Quantity);
        List<StoredItem> items =
        [
            .. owned
                .Select(item => moves.TryGetValue(item.ItemUid, out var to) ? item with { Place = to } : item)
                .Select(item => merges.TryGetValue(item.ItemUid, out var quantity)
                    ? item with { Details = item.Details with { Quantity = quantity } }
                    : item),
            .. placement.Added.Select(item => new StoredItem(_nextItemUid++, item.Place, item.Details)),
        ];
        _items[characterId] = items;
    }

    public ValueTask<ExpiryResult> RemoveExpiredAsync(uint characterId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var owned = ItemsOf(characterId);
            StoredItem[] removed = [.. owned.Where(item => InventoryRules.HasExpired(item.Details, now))];
            if (removed.Length > 0)
            {
                _items[characterId] = [.. owned.Except(removed)];
            }

            return ValueTask.FromResult(new ExpiryResult(removed, ItemsOf(characterId)));
        }
    }

    private StoredItem[] ItemsOf(uint characterId) =>
        _items.TryGetValue(characterId, out var items)
            ? [.. items.OrderBy(item => item.Place.Kind).ThenBy(item => item.Place.Position)]
            : [];

    // The character as it looks now: what it was created with, and what it wears over that.
    // Only the parts it was created with are kept in it, so that writing it back after a
    // match never makes a worn item one of them.
    private Character Dressed(Character character)
    {
        var appearance = character.Appearance;
        var equipment = InventoryRules.Equipment(ItemsOf(character.CharacterId));
        return character with
        {
            Appearance = new(appearance.Gender, appearance.Field08, appearance.Field0C, InventoryRules.Look(appearance.Slots, equipment)),
        };
    }
}
