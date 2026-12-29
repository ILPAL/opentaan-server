using System.Buffers;

namespace OpenTaan.Protocol.Items;

/// <summary>One of a selected character's inventories, as it is now: sent to its own connection after it changes.</summary>
/// <remarks>
/// The client replaces the inventory of the same type id with this one, whole. It
/// ignores an inventory whose type id it was never given, and a slot it holds no
/// character in.
/// </remarks>
/// <param name="CharacterSlot">The account's place in the login, whose character this is.</param>
/// <param name="Inventory">The whole inventory.</param>
[WireClass("PcUpdateInventory")]
public sealed record PcUpdateInventory(byte CharacterSlot, Inventory Inventory) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PcUpdateInventory>.RegistryId;

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    public static PacketReadResult<PcUpdateInventory> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var characterSlot = reader.ReadByte();
        var inventory = Inventory.ReadFrom(ref reader);
        return reader.Finish(new PcUpdateInventory(characterSlot, inventory));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(CharacterSlot);
        Inventory.WriteTo(writer);
    }
}
