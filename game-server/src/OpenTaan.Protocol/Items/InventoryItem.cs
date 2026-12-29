namespace OpenTaan.Protocol.Items;

/// <summary>One stack of items in an inventory, written inline: it has no id of its own.</summary>
/// <remarks>
/// Its abilities come last, behind a presence flag. An item without a list, unlike one
/// whose list is empty, is described by the abilities its kind always has, if any.
/// </remarks>
/// <param name="ItemUid">The server's id for this stack, which the client sends back to name it.</param>
/// <param name="Position">
/// Where it is. In an equipment inventory, the part of the appearance it is worn as; in
/// an item inventory, its place on the page.
/// </param>
/// <param name="ItemId">What it is, looked up in the client's game data.</param>
/// <param name="Quantity">How many are stacked here.</param>
/// <param name="Field12">Meaning not established yet. Servers have sent 0.</param>
/// <param name="ExpiresAt">When it expires, or <see cref="GameDateTime.Never"/>.</param>
/// <param name="Variant1">The first variant, such as a colour, as an appearance's part has.</param>
/// <param name="Variant2">The second variant.</param>
/// <param name="Variant3">The third variant.</param>
/// <param name="Options">The abilities of this very item, or null when it has none of its own.</param>
public readonly record struct InventoryItem(
    ulong ItemUid,
    byte Position,
    uint ItemId,
    ushort Quantity,
    byte Field12,
    GameDateTime ExpiresAt,
    ushort Variant1,
    ushort Variant2,
    ushort Variant3,
    OptionList? Options = null)
{
    /// <summary>The fewest bytes one occupies: its fields and a cleared presence flag.</summary>
    internal const int MinimumSize = sizeof(ulong) + sizeof(byte) + sizeof(uint) + sizeof(ushort) + sizeof(byte) + sizeof(uint)
        + (3 * sizeof(ushort)) + sizeof(byte);

    internal static InventoryItem ReadFrom(ref PacketReader reader) =>
        new(
            reader.ReadUInt64(),
            reader.ReadByte(),
            reader.ReadUInt32(),
            reader.ReadUInt16(),
            reader.ReadByte(),
            GameDateTime.ReadFrom(ref reader),
            reader.ReadUInt16(),
            reader.ReadUInt16(),
            reader.ReadUInt16(),
            reader.ReadBoolean() ? OptionList.ReadFrom(ref reader) : null);

    internal void WriteTo(PacketWriter writer)
    {
        writer.WriteUInt64(ItemUid);
        writer.WriteByte(Position);
        writer.WriteUInt32(ItemId);
        writer.WriteUInt16(Quantity);
        writer.WriteByte(Field12);
        ExpiresAt.WriteTo(writer);
        writer.WriteUInt16(Variant1);
        writer.WriteUInt16(Variant2);
        writer.WriteUInt16(Variant3);
        writer.WriteBoolean(Options is not null);
        Options?.WriteTo(writer);
    }
}
