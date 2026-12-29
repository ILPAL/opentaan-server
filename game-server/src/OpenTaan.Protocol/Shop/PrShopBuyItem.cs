using System.Buffers;

namespace OpenTaan.Protocol.Shop;

/// <summary>How buying a row of the shop went, as the client tells the player.</summary>
/// <remarks>
/// The client has a message for each value listed here and shows its message for an
/// error it does not explain for any other, such as <see cref="Failed"/>. It also has
/// one for 160, which sends the player to sign up for cash; this server never sends it.
/// </remarks>
public enum BuyStatus : uint
{
    /// <summary>Bought. The client puts what was bought on the shop's mannequin.</summary>
    Bought = 0,

    /// <summary>The client's message for an error it does not explain.</summary>
    Failed = 1,

    /// <summary>The client's message for an inventory with no room left.</summary>
    InventoryFull = 150,

    /// <summary>The client's message for an item the character already has.</summary>
    AlreadyOwned = 151,

    /// <summary>The client's message for too little gold, or for too little league money when the row is sold for it.</summary>
    NotEnoughGold = 152,

    /// <summary>The client's message for an item sold only in a PC room.</summary>
    PcRoomOnly = 153,

    /// <summary>The client's message about the account's cash information.</summary>
    CashInfo = 154,

    /// <summary>The client's message for an error with cash.</summary>
    CashError = 155,

    /// <summary>The client's message for too little cash.</summary>
    NotEnoughCash = 156,

    /// <summary>The client's message for the most bingo cards a character can have.</summary>
    BingoLimit = 157,

    /// <summary>The client's message for an item of the Valentine's Day event.</summary>
    Valentine = 158,

    /// <summary>The client's message for an item of the White Day event.</summary>
    WhiteDay = 159,
}

/// <summary>The answer to one <see cref="PqShopBuyItem"/>.</summary>
/// <remarks>
/// The client changes no balance and no inventory on it: the server sends those as they
/// are now, before this answer or after it.
/// </remarks>
/// <param name="Status">How it went.</param>
/// <param name="WearsAfterBuying">The request's own flag, sent back.</param>
/// <param name="ShopItemId">The row of the shop the request named.</param>
[WireClass("PrShopBuyItem")]
public sealed record PrShopBuyItem(BuyStatus Status, bool WearsAfterBuying, uint ShopItemId) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PrShopBuyItem>.RegistryId;

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    public static PacketReadResult<PrShopBuyItem> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var status = (BuyStatus)reader.ReadUInt32();
        var wearsAfterBuying = reader.ReadBoolean();
        var shopItemId = reader.ReadUInt32();
        return reader.Finish(new PrShopBuyItem(status, wearsAfterBuying, shopItemId));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32((uint)Status);
        writer.WriteBoolean(WearsAfterBuying);
        writer.WriteUInt32(ShopItemId);
    }
}
