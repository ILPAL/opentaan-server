using System.Buffers;

namespace OpenTaan.Protocol.Shop;

/// <summary>The client asks to give the rows in the player's cart to another character, with a message.</summary>
/// <remarks>
/// <para>
/// The client sends one for the whole cart and sends no other gift until the answer,
/// <see cref="PrShopGiftItem"/>, comes. It offers the player's friends and guild members
/// as recipients.
/// </para>
/// <para>
/// The totals and the costs are what the client shows, which a modified client can
/// change: what the rows cost is in the client's own game data, which the server must
/// have too.
/// </para>
/// </remarks>
/// <param name="CharacterSlot">The account's place in the login, whose character gives.</param>
/// <param name="SenderId">The character that gives.</param>
/// <param name="SenderName">Its name.</param>
/// <param name="RecipientId">The character to receive the gift, as the client knows it.</param>
/// <param name="RecipientName">Its name.</param>
/// <param name="GoldTotal">The gold the client says the cart costs.</param>
/// <param name="CashTotal">The cash the client says the cart costs.</param>
/// <param name="Message">The message the player wrote.</param>
/// <param name="Items">The rows in the cart.</param>
[WireClass("PcShopGiftItem")]
public sealed record PcShopGiftItem(
    byte CharacterSlot,
    uint SenderId,
    string SenderName,
    uint RecipientId,
    string RecipientName,
    uint GoldTotal,
    uint CashTotal,
    string Message,
    IReadOnlyList<GiftItem> Items) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PcShopGiftItem>.RegistryId;

    /// <summary>The rows in the cart.</summary>
    public IReadOnlyList<GiftItem> Items { get; } = Items ?? throw new ArgumentNullException(nameof(Items));

    /// <summary>Whether <paramref name="other"/> carries the same fields and the same rows in the same order.</summary>
    public bool Equals(PcShopGiftItem? other) =>
        other is not null
        && CharacterSlot == other.CharacterSlot
        && SenderId == other.SenderId
        && SenderName == other.SenderName
        && RecipientId == other.RecipientId
        && RecipientName == other.RecipientName
        && GoldTotal == other.GoldTotal
        && CashTotal == other.CashTotal
        && Message == other.Message
        && Items.SequenceEqual(other.Items);

    /// <summary>A hash of the fields and every row, consistent with <see cref="Equals(PcShopGiftItem)"/>.</summary>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(CharacterSlot);
        hash.Add(SenderId);
        hash.Add(SenderName);
        hash.Add(RecipientId);
        hash.Add(RecipientName);
        hash.Add(GoldTotal);
        hash.Add(CashTotal);
        hash.Add(Message);
        foreach (var item in Items)
        {
            hash.Add(item);
        }

        return hash.ToHashCode();
    }

    /// <summary>Reads a body the client sent.</summary>
    public static PacketReadResult<PcShopGiftItem> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var characterSlot = reader.ReadByte();
        var senderId = reader.ReadUInt32();
        var senderName = reader.ReadUtf16String();
        var recipientId = reader.ReadUInt32();
        var recipientName = reader.ReadUtf16String();
        var goldTotal = reader.ReadUInt32();
        var cashTotal = reader.ReadUInt32();
        var message = reader.ReadUtf16String();
        var items = reader.ReadList(GiftItem.Size, GiftItem.ReadFrom);
        return reader.Finish(new PcShopGiftItem(
            characterSlot, senderId, senderName, recipientId, recipientName, goldTotal, cashTotal, message, items));
    }

    /// <summary>Writes the body, as the client would.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(CharacterSlot);
        writer.WriteUInt32(SenderId);
        writer.WriteUtf16String(SenderName);
        writer.WriteUInt32(RecipientId);
        writer.WriteUtf16String(RecipientName);
        writer.WriteUInt32(GoldTotal);
        writer.WriteUInt32(CashTotal);
        writer.WriteUtf16String(Message);
        writer.WriteList(Items, static (list, item) => item.WriteTo(list));
    }
}
