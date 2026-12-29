using System.Buffers;

namespace OpenTaan.Protocol.Shop;

/// <summary>Where one of the items a shop row sells is to go, as the client asks for it.</summary>
/// <remarks>
/// The client fills one for each of the row's two items, whether the row has a second
/// item or not; the server knows which items the row sells, and so how many of these
/// mean anything.
/// </remarks>
/// <param name="InventoryTypeId">
/// The inventory the client asks for the item to go to: the equipment when the player
/// wears it after buying, the items otherwise.
/// </param>
/// <param name="PartPosition">
/// The part of the appearance it is to be worn as, or <see cref="ShopBuyTarget.NoPart"/>
/// when it goes to the items.
/// </param>
/// <param name="ItemInventoryTypeId">The character's item inventory, whichever inventory the item goes to.</param>
/// <param name="Variant1">The first variant chosen, such as a colour.</param>
/// <param name="Variant2">The second variant chosen.</param>
/// <param name="Variant3">The third variant chosen.</param>
public readonly record struct ShopBuyTarget(
    uint InventoryTypeId,
    byte PartPosition,
    uint ItemInventoryTypeId,
    ushort Variant1,
    ushort Variant2,
    ushort Variant3)
{
    /// <summary>The part position of an item that is not to be worn.</summary>
    public const byte NoPart = 0xFF;
}

/// <summary>The client asks to buy one row of the shop, for gold, cash or league money.</summary>
/// <remarks>
/// <para>
/// The client sends one of these for each row in the player's cart and counts the
/// answers, <see cref="PrShopBuyItem"/>: it redraws its balances once every row is
/// answered, and never takes the price off them itself. The server charges, and says
/// so with the balance it leaves.
/// </para>
/// <para>
/// The request names the row, not what it sells: what a row sells, and at what price, is
/// in the client's own game data, which the server must have too. The price here is
/// what the client shows, which a modified client can change.
/// </para>
/// </remarks>
/// <param name="CharacterSlot">The account's place in the login, whose character buys.</param>
/// <param name="CharacterId">The character that buys.</param>
/// <param name="WearsAfterBuying">Whether the player asked to wear what the row sells once it is bought.</param>
/// <param name="ShopItemId">The row of the shop.</param>
/// <param name="Price">The price the client shows for the row.</param>
/// <param name="FirstItem">Where the row's first item is to go.</param>
/// <param name="SecondItem">Where the row's second item, if it has one, is to go.</param>
[WireClass("PqShopBuyItem")]
public sealed record PqShopBuyItem(
    byte CharacterSlot,
    uint CharacterId,
    bool WearsAfterBuying,
    uint ShopItemId,
    uint Price,
    ShopBuyTarget FirstItem,
    ShopBuyTarget SecondItem) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PqShopBuyItem>.RegistryId;

    /// <summary>Reads a body the client sent.</summary>
    public static PacketReadResult<PqShopBuyItem> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var characterSlot = reader.ReadByte();
        var characterId = reader.ReadUInt32();
        var wearsAfterBuying = reader.ReadBoolean();
        var shopItemId = reader.ReadUInt32();
        var price = reader.ReadUInt32();
        var firstItem = ReadTarget(ref reader);
        var secondItem = ReadTarget(ref reader);
        return reader.Finish(new PqShopBuyItem(characterSlot, characterId, wearsAfterBuying, shopItemId, price, firstItem, secondItem));
    }

    /// <summary>Writes the body, as the client would.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(CharacterSlot);
        writer.WriteUInt32(CharacterId);
        writer.WriteBoolean(WearsAfterBuying);
        writer.WriteUInt32(ShopItemId);
        writer.WriteUInt32(Price);
        WriteTarget(writer, FirstItem);
        WriteTarget(writer, SecondItem);
    }

    private static ShopBuyTarget ReadTarget(ref PacketReader reader) =>
        new(reader.ReadUInt32(), reader.ReadByte(), reader.ReadUInt32(), reader.ReadUInt16(), reader.ReadUInt16(), reader.ReadUInt16());

    private static void WriteTarget(PacketWriter writer, ShopBuyTarget target)
    {
        writer.WriteUInt32(target.InventoryTypeId);
        writer.WriteByte(target.PartPosition);
        writer.WriteUInt32(target.ItemInventoryTypeId);
        writer.WriteUInt16(target.Variant1);
        writer.WriteUInt16(target.Variant2);
        writer.WriteUInt16(target.Variant3);
    }
}
