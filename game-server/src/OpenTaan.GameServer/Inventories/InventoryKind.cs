using OpenTaan.Protocol.Characters;

namespace OpenTaan.GameServer.Inventories;

/// <summary>Which of a selected character's three inventories one is.</summary>
public enum InventoryKind : byte
{
    /// <summary>What the character wears, one item to a part of its appearance.</summary>
    Equipment = 1,

    /// <summary>Everything else it owns.</summary>
    Items = 2,

    /// <summary>Its bingo cards.</summary>
    Bingo = 3,
}

/// <summary>How many positions each inventory a character keeps items in has.</summary>
public static class InventoryCapacity
{
    // The client's items page has this many places. It draws an item at the place its
    // position names without checking it against them, so no item may be past them.
    private const int ItemsPage = 80;

    /// <summary>The positions of an inventory of <paramref name="kind"/>, numbered from 0.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind"/> is not an inventory this server keeps items in.</exception>
    public static int Of(InventoryKind kind) => kind switch
    {
        // One to a part of the appearance it dresses.
        InventoryKind.Equipment => AppearanceSlot.Count,
        InventoryKind.Items => ItemsPage,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "This server keeps no items in that inventory."),
    };
}

/// <summary>The type ids this server gives a selected character's inventories.</summary>
/// <remarks>
/// The client knows an inventory only by the type id it is given at selection. This
/// server numbers them in the order of the account slots, one of each kind to a slot,
/// so a type id says both whose inventory it is and which.
/// </remarks>
internal static class InventoryTypeIds
{
    private static readonly int KindsPerSlot = Enum.GetValues<InventoryKind>().Length;

    /// <summary>The type id of the <paramref name="kind"/> inventory of the character in <paramref name="characterSlot"/>.</summary>
    public static uint Of(int characterSlot, InventoryKind kind) => (uint)((characterSlot * KindsPerSlot) + (int)kind);

    /// <summary>
    /// The slot and kind of the inventory <paramref name="typeId"/> is the type id of, as
    /// <see cref="Of"/> gives it, or null when it is none that this server gives.
    /// </summary>
    public static (int CharacterSlot, InventoryKind Kind)? Find(uint typeId)
    {
        if (typeId == 0)
        {
            return null;
        }

        // The kinds are numbered from 1, as Of counts them.
        var kind = (InventoryKind)(((typeId - 1) % (uint)KindsPerSlot) + 1);
        return Enum.IsDefined(kind) ? ((int)((typeId - 1) / (uint)KindsPerSlot), kind) : null;
    }
}
