using System.Buffers;

namespace OpenTaan.Protocol.Bingo;

/// <summary>The client asks to put a material from an inventory in a cell of a bingo card.</summary>
/// <remarks>
/// The client sends no other bingo request until an answer comes, so each one is answered
/// with <see cref="PrFillBingoCell"/>. The client picks the cell itself, at random among the
/// empty ones that take the material.
/// </remarks>
/// <param name="CharacterSlot">The account's place in the login, whose character this is.</param>
/// <param name="CardId">The card's <see cref="BingoCard.CardId"/>.</param>
/// <param name="CellUid">The cell's <see cref="BingoCell.CellUid"/>.</param>
/// <param name="Position">The cell's <see cref="BingoCell.Position"/>.</param>
/// <param name="MaterialUid">The stack the material is taken from. When the player picks the item, as for a ring, the client sends only the low 32 bits of its id, the rest 0.</param>
/// <param name="InventoryTypeId">The inventory the client says the stack is in. When the player picks the item, always the item inventory.</param>
/// <param name="MaterialItemId">The item the cell takes.</param>
[WireClass("PqFillBingoCell")]
public sealed record PqFillBingoCell(byte CharacterSlot, uint CardId, ulong CellUid, byte Position, ulong MaterialUid, uint InventoryTypeId, uint MaterialItemId) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PqFillBingoCell>.RegistryId;

    /// <summary>Reads a body the client sent.</summary>
    public static PacketReadResult<PqFillBingoCell> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var characterSlot = reader.ReadByte();
        var cardId = reader.ReadUInt32();
        var cellUid = reader.ReadUInt64();
        var position = reader.ReadByte();
        var materialUid = reader.ReadUInt64();
        var inventoryTypeId = reader.ReadUInt32();
        var materialItemId = reader.ReadUInt32();
        return reader.Finish(new PqFillBingoCell(characterSlot, cardId, cellUid, position, materialUid, inventoryTypeId, materialItemId));
    }

    /// <summary>Writes the body, as the client would.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(CharacterSlot);
        writer.WriteUInt32(CardId);
        writer.WriteUInt64(CellUid);
        writer.WriteByte(Position);
        writer.WriteUInt64(MaterialUid);
        writer.WriteUInt32(InventoryTypeId);
        writer.WriteUInt32(MaterialItemId);
    }
}
