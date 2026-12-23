using OpenTaan.Protocol;

namespace OpenTaan.GameServer.DataSub;

/// <summary>A card of the client's bingo card table, every field of it kept.</summary>
/// <remarks>
/// A field named by where the client keeps it is one whose order and width are known, and
/// not its meaning.
/// </remarks>
/// <param name="Key">The key the table files the card under: in the client's table, its <paramref name="Id"/>.</param>
/// <param name="ObjectKey">The key the record stream gives the card: in the client's table, its place among the objects written, from 0.</param>
/// <param name="Id">The card's id.</param>
/// <param name="Title">The name the client shows.</param>
/// <param name="Field10">An 8-bit field.</param>
/// <param name="GridSize">How many cells wide and high the card is.</param>
/// <param name="RequiredLines">How many full lines complete it.</param>
/// <param name="Texture">The name of its picture.</param>
/// <param name="Field18">An 8-bit field.</param>
/// <param name="Items">The materials its cells take, one for each cell that takes one, in order.</param>
/// <param name="Cells">Its cells, in the table's order, which need not be that of their positions.</param>
/// <param name="Rewards">What completing it can give, in order.</param>
[WireClass("BingoCardDef")]
public sealed record BingoCardDef(
    uint Key,
    ushort ObjectKey,
    uint Id,
    string Title,
    byte Field10,
    byte GridSize,
    byte RequiredLines,
    string Texture,
    byte Field18,
    IReadOnlyList<BingoItemDef> Items,
    IReadOnlyList<BingoCellDef> Cells,
    IReadOnlyList<BingoRewardDef> Rewards)
{
    /// <summary>The fewest bytes one takes in the table: with empty texts and lists.</summary>
    internal const int MinimumSize = sizeof(uint) + RecordObject.HeaderSize + sizeof(uint) + (4 * sizeof(byte)) + (5 * sizeof(uint));

    /// <summary>Reads one, from its key in the table to its last reward.</summary>
    internal static BingoCardDef Read(ref PacketReader reader) => new(
        Key: reader.ReadUInt32(),
        ObjectKey: RecordObject.ReadHeader<BingoCardDef>(ref reader),
        Id: reader.ReadUInt32(),
        Title: reader.ReadUtf16String(),
        Field10: reader.ReadByte(),
        GridSize: reader.ReadByte(),
        RequiredLines: reader.ReadByte(),
        Texture: reader.ReadUtf16String(),
        Field18: reader.ReadByte(),
        Items: reader.ReadList(BingoItemDef.MinimumSize, BingoItemDef.Read),
        Cells: reader.ReadList(BingoCellDef.Size, BingoCellDef.Read),
        Rewards: reader.ReadList(BingoRewardDef.Size, BingoRewardDef.Read));

    /// <summary>Writes it as <see cref="Read"/> reads it.</summary>
    internal void Write(PacketWriter writer)
    {
        writer.WriteUInt32(Key);
        RecordObject.WriteHeader<BingoCardDef>(writer, ObjectKey);
        writer.WriteUInt32(Id);
        writer.WriteUtf16String(Title);
        writer.WriteByte(Field10);
        writer.WriteByte(GridSize);
        writer.WriteByte(RequiredLines);
        writer.WriteUtf16String(Texture);
        writer.WriteByte(Field18);
        writer.WriteList(Items, static (writer, item) => item.Write(writer));
        writer.WriteList(Cells, static (writer, cell) => cell.Write(writer));
        writer.WriteList(Rewards, static (writer, reward) => reward.Write(writer));
    }
}
