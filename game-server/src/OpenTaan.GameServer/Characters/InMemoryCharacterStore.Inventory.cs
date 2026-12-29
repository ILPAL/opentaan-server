using OpenTaan.GameServer.Inventories;
using OpenTaan.Protocol.Characters;
using OpenTaan.Protocol.Items;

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

    public ValueTask<RenameResult> RenameAsync(uint characterId, UsedItem item, string name, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(name);

        lock (_lock)
        {
            if (!_characters.TryGetValue(characterId, out var character))
            {
                return ValueTask.FromResult(RenameResult.Refused(RenameOutcome.NoSuchCharacter));
            }

            var owned = ItemsOf(characterId);
            if (InventoryRules.Use(owned, item) is not { } use)
            {
                return ValueTask.FromResult(RenameResult.Refused(RenameOutcome.NotAsSeen));
            }

            if (InventoryRules.HasExpired(use.Item.Details, now))
            {
                return ValueTask.FromResult(RenameResult.Refused(RenameOutcome.Expired));
            }

            if (!CharacterNames.IsNewName(character.Name, name) || (_names.TryGetValue(name, out var holder) && holder != characterId))
            {
                return ValueTask.FromResult(RenameResult.Refused(RenameOutcome.NameTaken));
            }

            _names.Remove(character.Name);
            _names.Add(name, characterId);
            _characters[characterId] = character with { Info = character.Info with { Name = name } };
            TakeLocked(characterId, owned, use);
            return ValueTask.FromResult(new RenameResult(
                RenameOutcome.Renamed, ItemsOf(characterId), new HashSet<InventoryKind> { item.Kind }));
        }
    }

    public ValueTask<SoulPointsResult> AddSoulPointsAsync(uint characterId, UsedItem item, uint points, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            if (!_characters.TryGetValue(characterId, out var character))
            {
                return ValueTask.FromResult(SoulPointsResult.Refused(SoulPointsOutcome.NoSuchCharacter));
            }

            var owned = ItemsOf(characterId);
            if (InventoryRules.Use(owned, item) is not { } use)
            {
                return ValueTask.FromResult(SoulPointsResult.Refused(SoulPointsOutcome.NotAsSeen));
            }

            if (InventoryRules.HasExpired(use.Item.Details, now))
            {
                return ValueTask.FromResult(SoulPointsResult.Refused(SoulPointsOutcome.Expired));
            }

            if (InventoryRules.WithSoulPoints(character.Info.SoulPoints, points) is not { } balance)
            {
                return ValueTask.FromResult(SoulPointsResult.Refused(SoulPointsOutcome.Full));
            }

            _characters[characterId] = character with { Info = character.Info with { SoulPoints = balance } };
            TakeLocked(characterId, owned, use);
            return ValueTask.FromResult(new SoulPointsResult(
                SoulPointsOutcome.Added, ItemsOf(characterId), new HashSet<InventoryKind> { item.Kind }));
        }
    }

    // Takes what is used of one of owned, the items of an existing character.
    private void TakeLocked(uint characterId, StoredItem[] owned, ItemUse use) =>
        _items[characterId] =
        [
            .. owned.Where(stored => stored.ItemUid != use.Item.ItemUid),
            .. use.Left > 0 ? [use.Item with { Details = use.Item.Details with { Quantity = use.Left } }] : Array.Empty<StoredItem>(),
        ];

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

    public ValueTask<IReadOnlyList<StoredItem>> GiveOptionsAsync(uint characterId, IReadOnlyDictionary<ulong, OptionList> options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);

        lock (_lock)
        {
            if (_items.TryGetValue(characterId, out var owned))
            {
                _items[characterId] =
                [
                    .. owned.Select(item => item.Details.Options is null && options.TryGetValue(item.ItemUid, out var given)
                        ? item with { Details = item.Details with { Options = given } }
                        : item),
                ];
            }

            return ValueTask.FromResult<IReadOnlyList<StoredItem>>(ItemsOf(characterId));
        }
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
        var owned = ItemsOf(character.CharacterId);
        var equipment = InventoryRules.Equipment(owned);
        var (place, rankedExperience) = _rankings?.StandingOf(character.CharacterId) ?? default;
        return character with
        {
            Info = character.Info with
            {
                GuildName = _guilds?.NameOf(character.CharacterId) ?? string.Empty,
                RankPlacement = place,
                RankScore = rankedExperience,
            },
            Appearance = new(appearance.Gender, appearance.Field08, appearance.Field0C, InventoryRules.Look(appearance.Slots, equipment)),
            Worn = InventoryRules.WornOf(owned, ItemTable),
        };
    }
}
