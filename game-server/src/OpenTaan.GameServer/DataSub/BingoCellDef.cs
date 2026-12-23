using OpenTaan.Protocol;

namespace OpenTaan.GameServer.DataSub;

/// <summary>A cell of a card of the client's bingo card table, every field of it kept.</summary>
/// <param name="ObjectKey">The key the record stream gives it.</param>
/// <param name="Position">Where it is on the card, row by row, from 0.</param>
/// <param name="Kind">What kind of cell it is, as <see cref="BingoCellKind"/> numbers them.</param>
/// <param name="ObjectiveId">The <see cref="BingoItemDef.Id"/> of the material it takes.</param>
/// <param name="MaterialItemId">The item that fills it, or 0 when it takes none.</param>
/// <param name="Required">How many of the item fill it.</param>
[WireClass("BingoCellDef")]
public sealed record BingoCellDef(ushort ObjectKey, byte Position, byte Kind, uint ObjectiveId, uint MaterialItemId, byte Required)
{
    /// <summary>The bytes one takes in the table.</summary>
    internal const int Size = RecordObject.HeaderSize + (3 * sizeof(byte)) + (2 * sizeof(uint));

    /// <summary>Reads one.</summary>
    internal static BingoCellDef Read(ref PacketReader reader) => new(
        ObjectKey: RecordObject.ReadHeader<BingoCellDef>(ref reader),
        Position: reader.ReadByte(),
        Kind: reader.ReadByte(),
        ObjectiveId: reader.ReadUInt32(),
        MaterialItemId: reader.ReadUInt32(),
        Required: reader.ReadByte());

    /// <summary>Writes it as <see cref="Read"/> reads it.</summary>
    internal void Write(PacketWriter writer)
    {
        RecordObject.WriteHeader<BingoCellDef>(writer, ObjectKey);
        writer.WriteByte(Position);
        writer.WriteByte(Kind);
        writer.WriteUInt32(ObjectiveId);
        writer.WriteUInt32(MaterialItemId);
        writer.WriteByte(Required);
    }
}
