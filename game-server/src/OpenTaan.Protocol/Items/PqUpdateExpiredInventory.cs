using System.Buffers;

namespace OpenTaan.Protocol.Items;

/// <summary>Asks which items of one inventory have expired. The answer is <see cref="PcExpiredItem"/>.</summary>
/// <param name="CharacterSlot">The account's place in the login, whose character this is.</param>
/// <param name="InventoryTypeId">The inventory to look in.</param>
[WireClass("PqUpdateExpiredInventory")]
public sealed record PqUpdateExpiredInventory(byte CharacterSlot, uint InventoryTypeId) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PqUpdateExpiredInventory>.RegistryId;

    /// <summary>Reads a body the client sent.</summary>
    public static PacketReadResult<PqUpdateExpiredInventory> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var characterSlot = reader.ReadByte();
        var inventoryTypeId = reader.ReadUInt32();
        return reader.Finish(new PqUpdateExpiredInventory(characterSlot, inventoryTypeId));
    }

    /// <summary>Writes the body, as the client would.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(CharacterSlot);
        writer.WriteUInt32(InventoryTypeId);
    }
}
