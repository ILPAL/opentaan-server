using OpenTaan.GameServer.Characters;
using OpenTaan.Protocol.Items;

namespace OpenTaan.GameServer.Inventories;

/// <summary>Keeps the items each character owns, what it wears of them, and what using them changes.</summary>
public interface IInventoryStore
{
    /// <summary>The items a character owns, by inventory and then position; none for a character that does not exist.</summary>
    ValueTask<IReadOnlyList<StoredItem>> ReadItemsAsync(uint characterId, CancellationToken cancellationToken);

    /// <summary>
    /// Gives a character every one of <paramref name="grants"/>, or none of them if they do
    /// not all fit. An item worn as a part takes that part of the equipment, and an item
    /// worn there already moves to the items page; any other item goes to the items page.
    /// </summary>
    /// <param name="characterId">The character.</param>
    /// <param name="grants">The items, placed in this order.</param>
    /// <param name="now">When they are given, from which their days are counted.</param>
    /// <param name="cancellationToken">Stops waiting.</param>
    /// <exception cref="ArgumentOutOfRangeException">A grant is of no item, of none of it, or one no inventory can hold.</exception>
    ValueTask<GrantResult> GrantAsync(uint characterId, IReadOnlyList<ItemGrant> grants, DateTimeOffset now,
        CancellationToken cancellationToken);

    /// <summary>
    /// Gives items a character owns abilities of their own, each by the item's id, unless it
    /// has some already: those it has stay as they are.
    /// </summary>
    /// <returns>Every item the character owns after it, as <see cref="ReadItemsAsync"/> orders them.</returns>
    ValueTask<IReadOnlyList<StoredItem>> GiveOptionsAsync(uint characterId, IReadOnlyDictionary<ulong, OptionList> options,
        CancellationToken cancellationToken);

    /// <summary>
    /// Takes from a character every item that has expired by <paramref name="now"/>, in
    /// every inventory. An item expires at the moment its expiry names.
    /// </summary>
    ValueTask<ExpiryResult> RemoveExpiredAsync(uint characterId, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// Moves one of a character's items to <paramref name="destination"/>, in the same
    /// inventory or another, if the character owns it as <paramref name="item"/> names it and
    /// the destination holds the item <paramref name="destinationItemId"/> names. The item there,
    /// if any, takes the moved item's place: the two swap.
    /// </summary>
    /// <param name="characterId">The character.</param>
    /// <param name="item">The item, where its owner's client shows it and as what.</param>
    /// <param name="destination">Where it goes, which may be where it is.</param>
    /// <param name="destinationItemId">What the client shows there, or 0 for nothing.</param>
    /// <param name="cancellationToken">Stops waiting.</param>
    /// <exception cref="ArgumentOutOfRangeException">A place is one no inventory has.</exception>
    ValueTask<InventoryChange> MoveAsync(uint characterId, SeenItem item, ItemPlace destination, uint destinationItemId,
        CancellationToken cancellationToken);

    /// <summary>Takes a whole stack from a character, if the character owns it as <paramref name="item"/> names it.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The place is one no inventory has.</exception>
    ValueTask<InventoryChange> DropAsync(uint characterId, SeenItem item, CancellationToken cancellationToken);

    /// <summary>
    /// Renames a character with one of its items, which it uses: one of the stack is taken,
    /// and a stack of one goes. Nothing changes unless the character owns the item as
    /// <paramref name="item"/> names it, the item has not expired by <paramref name="now"/>, and
    /// <paramref name="name"/> is a new name for it that no other character has, compared as
    /// <see cref="CharacterNames.Comparer"/> does; so of two renames to one name at once, at most
    /// one takes it.
    /// </summary>
    /// <param name="characterId">The character.</param>
    /// <param name="item">The item, as its owner's client names it.</param>
    /// <param name="name">The new name. Its rules are checked by the caller.</param>
    /// <param name="now">The moment the item is used at.</param>
    /// <param name="cancellationToken">Stops waiting.</param>
    ValueTask<RenameResult> RenameAsync(uint characterId, UsedItem item, string name, DateTimeOffset now,
        CancellationToken cancellationToken);

    /// <summary>
    /// Gives a character soul points with one of its items, which it uses: one of the stack is
    /// taken, and a stack of one goes. Nothing changes unless the character owns the item as
    /// <paramref name="item"/> names it, the item has not expired by <paramref name="now"/>, and
    /// the points fit, as <see cref="InventoryRules.WithSoulPoints"/> says.
    /// </summary>
    /// <param name="characterId">The character.</param>
    /// <param name="item">The item, as its owner's client names it.</param>
    /// <param name="points">How many soul points it gives.</param>
    /// <param name="now">The moment the item is used at.</param>
    /// <param name="cancellationToken">Stops waiting.</param>
    ValueTask<SoulPointsResult> AddSoulPointsAsync(uint characterId, UsedItem item, uint points, DateTimeOffset now,
        CancellationToken cancellationToken);
}

/// <summary>What became of an item used for its soul points.</summary>
public enum SoulPointsOutcome : byte
{
    /// <summary>The character has the points, and the item is used.</summary>
    Added,

    /// <summary>The character would have more than an item may bring it to, and nothing changed.</summary>
    Full,

    /// <summary>The character owns no item as the request names it, and nothing changed.</summary>
    NotAsSeen,

    /// <summary>The item has expired, and nothing changed.</summary>
    Expired,

    /// <summary>There is no such character.</summary>
    NoSuchCharacter,
}

/// <summary>What became of an item used for its soul points and, once used, everything the character owns after it.</summary>
/// <param name="Outcome">What became of it.</param>
/// <param name="Items">Every item the character owns after it, as <see cref="IInventoryStore.ReadItemsAsync"/> orders them; none unless added.</param>
/// <param name="Changed">The inventories using the item changed, whose contents the client is to be sent again; none unless added.</param>
public sealed record SoulPointsResult(SoulPointsOutcome Outcome, IReadOnlyList<StoredItem> Items, IReadOnlySet<InventoryKind> Changed)
{
    /// <summary>A use that changed nothing, for <paramref name="outcome"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="outcome"/> is <see cref="SoulPointsOutcome.Added"/>.</exception>
    public static SoulPointsResult Refused(SoulPointsOutcome outcome) =>
        outcome == SoulPointsOutcome.Added
            ? throw new ArgumentOutOfRangeException(nameof(outcome), outcome, "A refusal gives a reason.")
            : new(outcome, [], new HashSet<InventoryKind>());
}

/// <summary>What became of a rename with an item.</summary>
public enum RenameOutcome : byte
{
    /// <summary>The character has the new name, and the item is used.</summary>
    Renamed,

    /// <summary>Another character has the name, or the character has it already, and nothing changed.</summary>
    NameTaken,

    /// <summary>The character owns no item as the request names it, and nothing changed.</summary>
    NotAsSeen,

    /// <summary>The item has expired, and nothing changed.</summary>
    Expired,

    /// <summary>There is no such character.</summary>
    NoSuchCharacter,
}

/// <summary>What became of a rename with an item and, once renamed, everything the character owns after it.</summary>
/// <param name="Outcome">What became of it.</param>
/// <param name="Items">Every item the character owns after it, as <see cref="IInventoryStore.ReadItemsAsync"/> orders them; none unless renamed.</param>
/// <param name="Changed">The inventories using the item changed, whose contents the client is to be sent again; none unless renamed.</param>
public sealed record RenameResult(RenameOutcome Outcome, IReadOnlyList<StoredItem> Items, IReadOnlySet<InventoryKind> Changed)
{
    /// <summary>A rename that changed nothing, for <paramref name="outcome"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="outcome"/> is <see cref="RenameOutcome.Renamed"/>.</exception>
    public static RenameResult Refused(RenameOutcome outcome) =>
        outcome == RenameOutcome.Renamed
            ? throw new ArgumentOutOfRangeException(nameof(outcome), outcome, "A refusal gives a reason.")
            : new(outcome, [], new HashSet<InventoryKind>());
}

/// <summary>What became of a move or a drop.</summary>
public enum ChangeOutcome : byte
{
    /// <summary>It was made.</summary>
    Done,

    /// <summary>The character's items are not as the request names them, and nothing changed.</summary>
    NotAsSeen,

    /// <summary>There is no such character.</summary>
    NoSuchCharacter,
}

/// <summary>What became of a move or a drop and, once done, everything the character owns after it.</summary>
/// <param name="Outcome">What became of it.</param>
/// <param name="Items">Every item the character owns after it, as <see cref="IInventoryStore.ReadItemsAsync"/> orders them; none unless done.</param>
/// <param name="Changed">The inventories it changed, whose contents the client is to be sent again; none unless done, nor for an item moved to where it is.</param>
public sealed record InventoryChange(ChangeOutcome Outcome, IReadOnlyList<StoredItem> Items, IReadOnlySet<InventoryKind> Changed)
{
    /// <summary>A change that changed nothing, for <paramref name="outcome"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="outcome"/> is <see cref="ChangeOutcome.Done"/>.</exception>
    public static InventoryChange Refused(ChangeOutcome outcome) =>
        outcome == ChangeOutcome.Done
            ? throw new ArgumentOutOfRangeException(nameof(outcome), outcome, "A refusal gives a reason.")
            : new(outcome, [], new HashSet<InventoryKind>());
}

/// <summary>What became of a grant.</summary>
public enum GrantOutcome : byte
{
    /// <summary>The character has every item.</summary>
    Granted,

    /// <summary>The items did not all fit, and none was given.</summary>
    InventoryFull,

    /// <summary>There is no such character.</summary>
    NoSuchCharacter,
}

/// <summary>What became of a grant and, once granted, everything the character owns after it.</summary>
/// <param name="Outcome">What became of it.</param>
/// <param name="Items">Every item the character owns after the grant, as <see cref="IInventoryStore.ReadItemsAsync"/> orders them; none unless granted.</param>
/// <param name="Changed">The inventories the grant changed, whose contents the client is to be sent again; none unless granted.</param>
public sealed record GrantResult(GrantOutcome Outcome, IReadOnlyList<StoredItem> Items, IReadOnlySet<InventoryKind> Changed)
{
    /// <summary>A grant that gave nothing, for <paramref name="outcome"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="outcome"/> is <see cref="GrantOutcome.Granted"/>.</exception>
    public static GrantResult Refused(GrantOutcome outcome) =>
        outcome == GrantOutcome.Granted
            ? throw new ArgumentOutOfRangeException(nameof(outcome), outcome, "A refusal gives a reason.")
            : new(outcome, [], new HashSet<InventoryKind>());
}

/// <summary>The items a character lost to their expiry, and everything it owns after.</summary>
/// <param name="Removed">The items taken, as <see cref="IInventoryStore.ReadItemsAsync"/> orders them; none for a character that does not exist.</param>
/// <param name="Items">Every item the character owns after, in the same order.</param>
public sealed record ExpiryResult(IReadOnlyList<StoredItem> Removed, IReadOnlyList<StoredItem> Items)
{
    /// <summary>The inventories the items were taken from, whose contents the client is to be sent again.</summary>
    public IReadOnlySet<InventoryKind> Changed => Removed.Select(item => item.Place.Kind).ToHashSet();
}
