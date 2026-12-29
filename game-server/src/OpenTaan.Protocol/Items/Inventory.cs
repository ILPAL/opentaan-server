namespace OpenTaan.Protocol.Items;

/// <summary>One of a character's inventories and everything in it.</summary>
/// <remarks>
/// The client knows an inventory only by its type id: the server chooses them, gives
/// each of a character's inventories its own when the character is selected, and names
/// the inventory by it in every packet after.
/// </remarks>
/// <param name="InventoryTypeId">Which inventory this is, and whose.</param>
/// <param name="Category">Meaning not established yet.</param>
/// <param name="SlotType">Meaning not established yet.</param>
/// <param name="Items">What it holds, in no particular order: each item says where it is.</param>
[WireClass("Inventory")]
public sealed record Inventory(uint InventoryTypeId, byte Category, byte SlotType, IReadOnlyList<InventoryItem> Items)
{
    /// <summary>The id that leads it, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<Inventory>.RegistryId;

    /// <summary>The fewest bytes it can occupy: its id, its fields and an empty item list.</summary>
    internal const int MinimumSize = sizeof(uint) + sizeof(uint) + sizeof(byte) + sizeof(byte) + sizeof(uint);

    /// <summary>What it holds.</summary>
    public IReadOnlyList<InventoryItem> Items { get; } = Items ?? throw new ArgumentNullException(nameof(Items));

    /// <summary>Whether <paramref name="other"/> is the same inventory holding the same items in the same order.</summary>
    /// <remarks>
    /// The items are compared one by one. A record compares a list by reference, so
    /// without this an inventory read from bytes would never equal the one they were
    /// written from.
    /// </remarks>
    public bool Equals(Inventory? other) =>
        other is not null
        && InventoryTypeId == other.InventoryTypeId
        && Category == other.Category
        && SlotType == other.SlotType
        && Items.SequenceEqual(other.Items);

    /// <summary>A hash of the fields and every item, consistent with <see cref="Equals(Inventory)"/>.</summary>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(InventoryTypeId);
        hash.Add(Category);
        hash.Add(SlotType);
        foreach (var item in Items)
        {
            hash.Add(item);
        }

        return hash.ToHashCode();
    }

    internal static Inventory ReadFrom(ref PacketReader reader)
    {
        reader.ExpectRegistryId(RegistryId);
        var inventoryTypeId = reader.ReadUInt32();
        var category = reader.ReadByte();
        var slotType = reader.ReadByte();
        var items = reader.ReadList(InventoryItem.MinimumSize, InventoryItem.ReadFrom);
        return new Inventory(inventoryTypeId, category, slotType, items);
    }

    internal void WriteTo(PacketWriter writer)
    {
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32(InventoryTypeId);
        writer.WriteByte(Category);
        writer.WriteByte(SlotType);
        writer.WriteList(Items, static (list, item) => item.WriteTo(list));
    }
}
