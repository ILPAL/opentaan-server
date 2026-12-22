namespace OpenTaan.Protocol.Shop;

/// <summary>One row of the shop given as a gift, as the client sends it.</summary>
/// <param name="ShopItemId">The row of the shop.</param>
/// <param name="Gold">The gold the client says it costs. For a row sold for cash, the client sends a value that means nothing.</param>
/// <param name="Cash">The cash the client says it costs.</param>
/// <param name="Variant1">The row's first variant, such as a colour.</param>
/// <param name="Variant2">The row's second variant.</param>
/// <param name="Variant3">The row's third variant.</param>
[WireClass("GiftItem")]
public sealed record GiftItem(uint ShopItemId, uint Gold, uint Cash, ushort Variant1, ushort Variant2, ushort Variant3)
{
    /// <summary>The id that leads it, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<GiftItem>.RegistryId;

    /// <summary>The bytes one occupies, its id included: every field has a fixed size.</summary>
    internal const int Size = sizeof(uint) + (3 * sizeof(uint)) + (3 * sizeof(ushort));

    internal static GiftItem ReadFrom(ref PacketReader reader)
    {
        reader.ExpectRegistryId(RegistryId);
        return new GiftItem(reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt16(), reader.ReadUInt16(), reader.ReadUInt16());
    }

    internal void WriteTo(PacketWriter writer)
    {
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32(ShopItemId);
        writer.WriteUInt32(Gold);
        writer.WriteUInt32(Cash);
        writer.WriteUInt16(Variant1);
        writer.WriteUInt16(Variant2);
        writer.WriteUInt16(Variant3);
    }
}
