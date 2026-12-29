using OpenTaan.Protocol;

namespace OpenTaan.GameServer.DataSub;

/// <summary>
/// A stock of the client's shop table, every field of it kept: what the shop shows as one
/// thing to buy, and the rows it holds, each one way to buy it.
/// </summary>
/// <remarks>
/// A field named by where the client keeps it is one whose order and width are known, and
/// not its meaning. The client's shop lists the stocks of the table's first map and, for
/// each, the rows it holds.
/// </remarks>
/// <param name="Id">The stock's id, which the table's first map files it under.</param>
/// <param name="Field18">A 16-bit field.</param>
/// <param name="Field1C">A text, such as the stock's name.</param>
/// <param name="Field20">A text, such as the name of a resource.</param>
/// <param name="Field24">A text, such as what the stock is.</param>
/// <param name="MinimumLevel">The lowest level a character may buy it at.</param>
/// <param name="Field2A">An 8-bit field.</param>
/// <param name="Rows">Its rows, in order.</param>
[WireClass("StockDef")]
public sealed record StockDef(
    uint Id,
    ushort Field18,
    string Field1C,
    string Field20,
    string Field24,
    ushort MinimumLevel,
    byte Field2A,
    IReadOnlyList<ObjectPlace<StockInst>> Rows)
{
    /// <summary>Reads its fields, its rows by <paramref name="readRow"/>.</summary>
    internal static StockDef Read(ref PacketReader reader, ElementReader<ObjectPlace<StockInst>> readRow) => new(
        Id: reader.ReadUInt32(),
        Field18: reader.ReadUInt16(),
        Field1C: reader.ReadUtf16String(),
        Field20: reader.ReadUtf16String(),
        Field24: reader.ReadUtf16String(),
        MinimumLevel: reader.ReadUInt16(),
        Field2A: reader.ReadByte(),
        Rows: reader.ReadList(RecordObject.SmallestPlace, readRow));

    /// <summary>Writes its fields as <see cref="Read"/> reads them.</summary>
    internal void Write(PacketWriter writer)
    {
        writer.WriteUInt32(Id);
        writer.WriteUInt16(Field18);
        writer.WriteUtf16String(Field1C);
        writer.WriteUtf16String(Field20);
        writer.WriteUtf16String(Field24);
        writer.WriteUInt16(MinimumLevel);
        writer.WriteByte(Field2A);
        writer.WriteList(Rows, static (writer, row) => RecordObject.WritePlace(writer, row, static (writer, row) => row.Write(writer)));
    }
}
