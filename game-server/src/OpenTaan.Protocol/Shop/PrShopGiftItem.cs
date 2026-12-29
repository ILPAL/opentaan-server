using System.Buffers;

namespace OpenTaan.Protocol.Shop;

/// <summary>How giving a cart went, as the client tells the player.</summary>
/// <remarks>
/// Every answer lets the client send another gift but one, 14, which this server never
/// sends: after it, the client waits for an answer that never comes, and sends no gift again.
/// </remarks>
public enum GiftResult : byte
{
    /// <summary>Sent.</summary>
    Sent = 0,

    /// <summary>The client's message for too little gold.</summary>
    NotEnoughGold = 1,

    /// <summary>The client's message for no character of that name.</summary>
    NoSuchCharacter = 2,

    /// <summary>The client's message for an item the recipient's gender cannot have.</summary>
    WrongGender = 3,

    /// <summary>The client's message for an item sold only in a PC room.</summary>
    PcRoomOnly = 5,

    /// <summary>The client's message about the account's cash information.</summary>
    CashInfo = 6,

    /// <summary>The client's message for too little cash.</summary>
    NotEnoughCash = 7,

    /// <summary>The client's message for an error in the shop's data.</summary>
    DataError = 8,

    /// <summary>The client's message for an event item.</summary>
    EventItem = 9,

    /// <summary>The client's message about bingo cards.</summary>
    BingoCard = 10,

    /// <summary>The client's message for a row sold for league money.</summary>
    LeagueItem = 11,

    /// <summary>The client's message for an item of the Valentine's Day event.</summary>
    Valentine = 12,

    /// <summary>The client's message for an item of the White Day event.</summary>
    WhiteDay = 13,
}

/// <summary>The answer to <see cref="PcShopGiftItem"/>.</summary>
/// <param name="Result">How it went.</param>
[WireClass("PrShopGiftItem")]
public sealed record PrShopGiftItem(GiftResult Result) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PrShopGiftItem>.RegistryId;

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    public static PacketReadResult<PrShopGiftItem> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var result = (GiftResult)reader.ReadByte();
        return reader.Finish(new PrShopGiftItem(result));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte((byte)Result);
    }
}
