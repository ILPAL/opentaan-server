using System.Buffers;

namespace OpenTaan.Protocol.Items;

/// <summary>The client asks to use one item, such as one that renames the character.</summary>
/// <remarks>
/// The client sends this only for the kinds of item it knows to be used this way, after
/// its own checks, and drops every other inventory request until the answer,
/// <see cref="PrUseInventoryItem"/>, comes.
/// </remarks>
/// <param name="CharacterSlot">The account's place in the login, whose character this is.</param>
/// <param name="ItemUid">The item.</param>
/// <param name="ItemId">What it is.</param>
/// <param name="InventoryTypeId">The inventory it is in.</param>
/// <param name="Text">What the player typed for it, such as the new name, or nothing.</param>
[WireClass("PqUseInventoryItem")]
public sealed record PqUseInventoryItem(byte CharacterSlot, ulong ItemUid, uint ItemId, uint InventoryTypeId, string Text) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PqUseInventoryItem>.RegistryId;

    /// <summary>Reads a body the client sent.</summary>
    public static PacketReadResult<PqUseInventoryItem> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var characterSlot = reader.ReadByte();
        var itemUid = reader.ReadUInt64();
        var itemId = reader.ReadUInt32();
        var inventoryTypeId = reader.ReadUInt32();
        var text = reader.ReadUtf16String();
        return reader.Finish(new PqUseInventoryItem(characterSlot, itemUid, itemId, inventoryTypeId, text));
    }

    /// <summary>Writes the body, as the client would.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(CharacterSlot);
        writer.WriteUInt64(ItemUid);
        writer.WriteUInt32(ItemId);
        writer.WriteUInt32(InventoryTypeId);
        writer.WriteUtf16String(Text);
    }
}
