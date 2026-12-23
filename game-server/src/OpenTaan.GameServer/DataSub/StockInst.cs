using OpenTaan.Protocol;

namespace OpenTaan.GameServer.DataSub;

/// <summary>
/// A row of the client's shop table, every field of it kept: one way to buy a stock, with
/// what it gives, what it sells for, and in which currency.
/// </summary>
/// <remarks>
/// A field named by where the client keeps it is one whose order and width are known, and
/// not its meaning. A row gives up to two items, each with a quantity and the days it lasts,
/// 0 for an item that never expires, and an item of id 0 is none. A buy request names the
/// row by its id, which the table's second map files it under.
/// </remarks>
/// <param name="Id">The row's id: the one a buy request names it by.</param>
/// <param name="Stock">The stock it is a row of.</param>
/// <param name="FirstItemId">The first item it gives, or 0.</param>
/// <param name="FirstQuantity">How many of the first item.</param>
/// <param name="FirstDays">The days the first item lasts, or 0 when it never expires.</param>
/// <param name="SecondItemId">The second item it gives, or 0.</param>
/// <param name="SecondQuantity">How many of the second item.</param>
/// <param name="SecondDays">The days the second item lasts, or 0 when it never expires.</param>
/// <param name="BingoCardId">The bingo card it sells, or 0.</param>
/// <param name="GivenGold">The gold it gives the buyer at once, or 0: in the client's table, only on rows paid in cash.</param>
/// <param name="Currency">What it is paid in: 0 gold, 1 cash, 2 league money.</param>
/// <param name="Price">What it costs.</param>
/// <param name="Field30">An 8-bit field.</param>
/// <param name="Field34">A text, such as a product code.</param>
/// <param name="Field38">An 8-bit field: in the client's table, 1 on every row a stock of the first map holds and 0 on the rest.</param>
[WireClass("StockInst")]
public sealed record StockInst(
    uint Id,
    ObjectPlace<StockDef> Stock,
    uint FirstItemId,
    ushort FirstQuantity,
    ushort FirstDays,
    uint SecondItemId,
    ushort SecondQuantity,
    ushort SecondDays,
    uint BingoCardId,
    uint GivenGold,
    byte Currency,
    uint Price,
    byte Field30,
    string Field34,
    byte Field38)
{
    /// <summary>Reads its fields, its stock by <paramref name="readStock"/>.</summary>
    internal static StockInst Read(ref PacketReader reader, ElementReader<ObjectPlace<StockDef>> readStock) => new(
        Id: reader.ReadUInt32(),
        Stock: readStock(ref reader),
        FirstItemId: reader.ReadUInt32(),
        FirstQuantity: reader.ReadUInt16(),
        FirstDays: reader.ReadUInt16(),
        SecondItemId: reader.ReadUInt32(),
        SecondQuantity: reader.ReadUInt16(),
        SecondDays: reader.ReadUInt16(),
        BingoCardId: reader.ReadUInt32(),
        GivenGold: reader.ReadUInt32(),
        Currency: reader.ReadByte(),
        Price: reader.ReadUInt32(),
        Field30: reader.ReadByte(),
        Field34: reader.ReadUtf16String(),
        Field38: reader.ReadByte());

    /// <summary>Writes its fields as <see cref="Read"/> reads them.</summary>
    internal void Write(PacketWriter writer)
    {
        writer.WriteUInt32(Id);
        RecordObject.WritePlace(writer, Stock, static (writer, stock) => stock.Write(writer));
        writer.WriteUInt32(FirstItemId);
        writer.WriteUInt16(FirstQuantity);
        writer.WriteUInt16(FirstDays);
        writer.WriteUInt32(SecondItemId);
        writer.WriteUInt16(SecondQuantity);
        writer.WriteUInt16(SecondDays);
        writer.WriteUInt32(BingoCardId);
        writer.WriteUInt32(GivenGold);
        writer.WriteByte(Currency);
        writer.WriteUInt32(Price);
        writer.WriteByte(Field30);
        writer.WriteUtf16String(Field34);
        writer.WriteByte(Field38);
    }
}
