using OpenTaan.Protocol;

namespace OpenTaan.GameServer.DataSub;

/// <summary>
/// A piece of a costume of the client's item table, every field of it kept: the items that
/// dress a character in a whole costume hold its pieces in order.
/// </summary>
/// <remarks>
/// A field named by where the client keeps it is one whose order and width are known, and
/// not its meaning.
/// </remarks>
/// <param name="Field08">An 8-bit field, such as the part of the appearance the piece dresses.</param>
/// <param name="Field0C">A text, such as the name of the resource the piece is drawn with.</param>
/// <param name="Field10">A text, such as the name of a resource that colours it.</param>
/// <param name="Field14">A text, such as the name of another resource that colours it.</param>
/// <param name="Field18">A text.</param>
[WireClass("ItemCostumeData")]
public sealed record ItemCostumeData(byte Field08, string Field0C, string Field10, string Field14, string Field18)
{
    /// <summary>Reads its fields.</summary>
    internal static ItemCostumeData Read(ref PacketReader reader) => new(
        Field08: reader.ReadByte(),
        Field0C: reader.ReadUtf16String(),
        Field10: reader.ReadUtf16String(),
        Field14: reader.ReadUtf16String(),
        Field18: reader.ReadUtf16String());

    /// <summary>Writes its fields as <see cref="Read"/> reads them.</summary>
    internal void Write(PacketWriter writer)
    {
        writer.WriteByte(Field08);
        writer.WriteUtf16String(Field0C);
        writer.WriteUtf16String(Field10);
        writer.WriteUtf16String(Field14);
        writer.WriteUtf16String(Field18);
    }
}
