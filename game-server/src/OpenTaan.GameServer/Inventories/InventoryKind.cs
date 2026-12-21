namespace OpenTaan.GameServer.Inventories;

/// <summary>Which of a selected character's three inventories one is.</summary>
internal enum InventoryKind : byte
{
    /// <summary>What the character wears, one item to a part of its appearance.</summary>
    Equipment = 1,

    /// <summary>Everything else it owns.</summary>
    Items = 2,

    /// <summary>Its bingo cards.</summary>
    Bingo = 3,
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
}
