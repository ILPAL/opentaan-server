using System.Buffers;

namespace OpenTaan.Protocol.Items;

/// <summary>How using an item went, as the client tells the player.</summary>
/// <remarks>The client shows 4 as it shows <see cref="Failed"/>, and any value above it as an empty message.</remarks>
public enum UseItemResult : byte
{
    /// <summary>
    /// Used. For an item that renames the character, the client takes the answer's text
    /// as the character's new name; for one that adds soul points, it adds the item's
    /// amount, as its own game data gives it, to the character's.
    /// </summary>
    Used = 0,

    /// <summary>The client's message for an error it does not explain.</summary>
    Failed = 1,

    /// <summary>The client's message for a name already taken.</summary>
    NameTaken = 2,

    /// <summary>The client's message that the character's soul points would go past their limit of 10,000.</summary>
    SoulPointsFull = 3,
}

/// <summary>The answer to <see cref="PqUseInventoryItem"/>.</summary>
/// <remarks>
/// The client shows a message for every answer about an item its game data has. What it
/// changes on its own, such as the character's name, it changes from this answer; the
/// item used up comes in the inventory the server sends.
/// </remarks>
/// <param name="CharacterSlot">The account's place in the login, whose character this is.</param>
/// <param name="ItemId">What was used.</param>
/// <param name="Result">How it went.</param>
/// <param name="Text">For a rename that was <see cref="UseItemResult.Used"/>, the new name; otherwise nothing.</param>
[WireClass("PrUseInventoryItem")]
public sealed record PrUseInventoryItem(byte CharacterSlot, uint ItemId, UseItemResult Result, string Text) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PrUseInventoryItem>.RegistryId;

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    public static PacketReadResult<PrUseInventoryItem> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var characterSlot = reader.ReadByte();
        var itemId = reader.ReadUInt32();
        var result = (UseItemResult)reader.ReadByte();
        var text = reader.ReadUtf16String();
        return reader.Finish(new PrUseInventoryItem(characterSlot, itemId, result, text));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(CharacterSlot);
        writer.WriteUInt32(ItemId);
        writer.WriteByte((byte)Result);
        writer.WriteUtf16String(Text);
    }
}
