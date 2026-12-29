using System.Buffers;

namespace OpenTaan.Protocol.Items;

/// <summary>The client asks to throw one stack of items away, after the player confirms it.</summary>
/// <remarks>
/// Until an answer comes, the client drops every other inventory request, so each one is
/// answered with <see cref="PrDropInventoryItem"/>.
/// </remarks>
/// <param name="AccountId">The account the character belongs to, as the client was told it at login.</param>
/// <param name="ItemUid">The stack.</param>
/// <param name="InventoryTypeId">The inventory it is in.</param>
/// <param name="Position">Where it is.</param>
/// <param name="ItemId">What it is.</param>
[WireClass("PqDropInventoryItem")]
public sealed record PqDropInventoryItem(uint AccountId, ulong ItemUid, uint InventoryTypeId, byte Position, uint ItemId) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PqDropInventoryItem>.RegistryId;

    /// <summary>Reads a body the client sent.</summary>
    public static PacketReadResult<PqDropInventoryItem> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var accountId = reader.ReadUInt32();
        var itemUid = reader.ReadUInt64();
        var inventoryTypeId = reader.ReadUInt32();
        var position = reader.ReadByte();
        var itemId = reader.ReadUInt32();
        return reader.Finish(new PqDropInventoryItem(accountId, itemUid, inventoryTypeId, position, itemId));
    }

    /// <summary>Writes the body, as the client would.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32(AccountId);
        writer.WriteUInt64(ItemUid);
        writer.WriteUInt32(InventoryTypeId);
        writer.WriteByte(Position);
        writer.WriteUInt32(ItemId);
    }
}
