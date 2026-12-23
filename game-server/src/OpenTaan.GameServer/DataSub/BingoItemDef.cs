using OpenTaan.Protocol;

namespace OpenTaan.GameServer.DataSub;

/// <summary>A material a card of the client's bingo card table lists, every field of it kept.</summary>
/// <param name="ObjectKey">The key the record stream gives it.</param>
/// <param name="Id">Its id, which the cell that takes it names as its <see cref="BingoCellDef.ObjectiveId"/>.</param>
/// <param name="ItemId">The item.</param>
/// <param name="Quantity">How many.</param>
/// <param name="Text">A text, empty in the client's table.</param>
[WireClass("BingoItemDef")]
public sealed record BingoItemDef(ushort ObjectKey, uint Id, uint ItemId, ushort Quantity, string Text)
{
    /// <summary>The fewest bytes one takes in the table: with an empty text.</summary>
    internal const int MinimumSize = RecordObject.HeaderSize + (3 * sizeof(uint)) + sizeof(ushort);

    /// <summary>Reads one.</summary>
    internal static BingoItemDef Read(ref PacketReader reader) => new(
        ObjectKey: RecordObject.ReadHeader<BingoItemDef>(ref reader),
        Id: reader.ReadUInt32(),
        ItemId: reader.ReadUInt32(),
        Quantity: reader.ReadUInt16(),
        Text: reader.ReadUtf16String());

    /// <summary>Writes it as <see cref="Read"/> reads it.</summary>
    internal void Write(PacketWriter writer)
    {
        RecordObject.WriteHeader<BingoItemDef>(writer, ObjectKey);
        writer.WriteUInt32(Id);
        writer.WriteUInt32(ItemId);
        writer.WriteUInt16(Quantity);
        writer.WriteUtf16String(Text);
    }
}
