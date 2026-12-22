using System.Buffers;

namespace OpenTaan.Protocol.Items;

/// <summary>The client asks to move one item: to another place in its inventory, or between inventories, as in putting it on.</summary>
/// <remarks>
/// The item is named by its id, where it is now and what it is, and the place it goes
/// to by the item already there, if any, which the two swap with. Until an answer comes,
/// the client drops every other inventory request, so each one is answered with
/// <see cref="PrMoveInventoryItem"/>.
/// </remarks>
/// <param name="AccountId">The account the character belongs to, as the client was told it at login.</param>
/// <param name="FromInventoryTypeId">The inventory the item is in.</param>
/// <param name="ItemUid">The item.</param>
/// <param name="FromPosition">Where it is.</param>
/// <param name="ItemId">What it is.</param>
/// <param name="ToInventoryTypeId">The inventory it goes to, which may be the one it is in.</param>
/// <param name="ToPosition">Where it goes.</param>
/// <param name="ToItemId">What is there now, or 0 for nothing.</param>
[WireClass("PqMoveInventoryItem")]
public sealed record PqMoveInventoryItem(
    uint AccountId,
    uint FromInventoryTypeId,
    ulong ItemUid,
    byte FromPosition,
    uint ItemId,
    uint ToInventoryTypeId,
    byte ToPosition,
    uint ToItemId) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PqMoveInventoryItem>.RegistryId;

    /// <summary>Reads a body the client sent.</summary>
    public static PacketReadResult<PqMoveInventoryItem> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var accountId = reader.ReadUInt32();
        var fromInventoryTypeId = reader.ReadUInt32();
        var itemUid = reader.ReadUInt64();
        var fromPosition = reader.ReadByte();
        var itemId = reader.ReadUInt32();
        var toInventoryTypeId = reader.ReadUInt32();
        var toPosition = reader.ReadByte();
        var toItemId = reader.ReadUInt32();
        return reader.Finish(new PqMoveInventoryItem(
            accountId, fromInventoryTypeId, itemUid, fromPosition, itemId, toInventoryTypeId, toPosition, toItemId));
    }

    /// <summary>Writes the body, as the client would.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32(AccountId);
        writer.WriteUInt32(FromInventoryTypeId);
        writer.WriteUInt64(ItemUid);
        writer.WriteByte(FromPosition);
        writer.WriteUInt32(ItemId);
        writer.WriteUInt32(ToInventoryTypeId);
        writer.WriteByte(ToPosition);
        writer.WriteUInt32(ToItemId);
    }
}
