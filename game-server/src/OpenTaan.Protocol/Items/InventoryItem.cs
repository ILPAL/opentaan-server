namespace OpenTaan.Protocol.Items;

/// <summary>One stack of items in an inventory, written inline: it has no id of its own.</summary>
/// <remarks>
/// The client can attach a list of options to an item, behind a presence flag. Nothing
/// this server sends needs one, so it is never sent, and an item that carries one is
/// refused as <see cref="PacketError.Unsupported"/>: its size cannot be known without
/// reading it.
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
public readonly record struct InventoryItem(
    ulong ItemUid,
    byte Position,
    uint ItemId,
    ushort Quantity,
    byte Field12,
    GameDateTime ExpiresAt,
    ushort Variant1,
    ushort Variant2,
    ushort Variant3)
{
    /// <summary>Bytes one occupies: its fields and the cleared presence flag.</summary>
    internal const int Size = sizeof(ulong) + sizeof(byte) + sizeof(uint) + sizeof(ushort) + sizeof(byte) + sizeof(uint)
        + (3 * sizeof(ushort)) + sizeof(byte);

    internal static InventoryItem ReadFrom(ref PacketReader reader)
    {
        var item = new InventoryItem(
            reader.ReadUInt64(),
            reader.ReadByte(),
            reader.ReadUInt32(),
            reader.ReadUInt16(),
            reader.ReadByte(),
            GameDateTime.ReadFrom(ref reader),
            reader.ReadUInt16(),
            reader.ReadUInt16(),
            reader.ReadUInt16());
        if (reader.ReadBoolean())
        {
            reader.Fail(PacketError.Unsupported);
        }

        return item;
    }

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
        writer.WriteBoolean(false);
    }
}
