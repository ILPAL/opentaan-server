using OpenTaan.Protocol;

namespace OpenTaan.GameServer.DataSub;

/// <summary>
/// One of the item definitions the client's item drop table starts with, every field of it
/// kept.
/// </summary>
/// <remarks>
/// A field named by where the client keeps it is one whose order and width are known, and
/// not its meaning.
/// </remarks>
/// <param name="Key">The key the table files the definition under: in the client's table, the definition's <paramref name="ItemId"/>.</param>
/// <param name="ObjectKey">The key the record stream gives the definition: in the client's table, its place among them, from 0.</param>
/// <param name="ItemId">The item it defines.</param>
/// <param name="Field0A">A 16-bit field.</param>
/// <param name="Field0C">A 16-bit field.</param>
/// <param name="Field10">A 32-bit field.</param>
/// <param name="Field14">A text, such as the name of a resource.</param>
/// <param name="Field18">A 32-bit field.</param>
/// <param name="Field1C">A 32-bit field.</param>
[WireClass("GameItemDef")]
public sealed record GameItemDef(
    ushort Key,
    ushort ObjectKey,
    ushort ItemId,
    ushort Field0A,
    ushort Field0C,
    uint Field10,
    string Field14,
    uint Field18,
    uint Field1C)
{
    /// <summary>The fewest bytes one takes in the table: with an empty text.</summary>
    internal const int MinimumSize = sizeof(ushort) + RecordObject.HeaderSize + (3 * sizeof(ushort)) + (4 * sizeof(uint));

    /// <summary>Reads one, from its key in the table to its last field.</summary>
    internal static GameItemDef Read(ref PacketReader reader)
    {
        var key = reader.ReadUInt16();
        var objectKey = RecordObject.ReadHeader<GameItemDef>(ref reader);
        return new GameItemDef(
            key,
            objectKey,
            ItemId: reader.ReadUInt16(),
            Field0A: reader.ReadUInt16(),
            Field0C: reader.ReadUInt16(),
            Field10: reader.ReadUInt32(),
            Field14: reader.ReadUtf16String(),
            Field18: reader.ReadUInt32(),
            Field1C: reader.ReadUInt32());
    }

    /// <summary>Writes it as <see cref="Read"/> reads it.</summary>
    internal void Write(PacketWriter writer)
    {
        writer.WriteUInt16(Key);
        RecordObject.WriteHeader<GameItemDef>(writer, ObjectKey);
        writer.WriteUInt16(ItemId);
        writer.WriteUInt16(Field0A);
        writer.WriteUInt16(Field0C);
        writer.WriteUInt32(Field10);
        writer.WriteUtf16String(Field14);
        writer.WriteUInt32(Field18);
        writer.WriteUInt32(Field1C);
    }
}
