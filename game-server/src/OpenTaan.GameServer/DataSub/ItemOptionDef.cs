using OpenTaan.Protocol;

namespace OpenTaan.GameServer.DataSub;

/// <summary>An ability of the client's item option table, every field of it kept: what the client says of it.</summary>
/// <param name="Key">The key the table files the ability under: in the client's table, its <paramref name="Type"/>.</param>
/// <param name="ObjectKey">The key the record stream gives it: in the client's table, its place among the objects written, from 0.</param>
/// <param name="Type">What the ability changes.</param>
/// <param name="Text">What the client shows of it, with the place its value goes.</param>
/// <param name="Decimals">How many decimals its value has.</param>
/// <param name="RangeMin">Its value at its weakest, or the largest number there is where the table gives it none.</param>
/// <param name="RangeMax">Its value at its strongest, or the largest number there is where the table gives it none.</param>
[WireClass("ItemOptionDef")]
public sealed record ItemOptionDef(byte Key, ushort ObjectKey, byte Type, string Text, byte Decimals, float RangeMin, float RangeMax)
{
    /// <summary>The fewest bytes one takes in the table: with an empty text.</summary>
    internal const int MinimumSize = sizeof(byte) + RecordObject.HeaderSize + (2 * sizeof(byte)) + sizeof(uint) + (2 * sizeof(float));

    /// <summary>Reads one, from its key in the table.</summary>
    internal static ItemOptionDef Read(ref PacketReader reader) => new(
        Key: reader.ReadByte(),
        ObjectKey: RecordObject.ReadHeader<ItemOptionDef>(ref reader),
        Type: reader.ReadByte(),
        Text: reader.ReadUtf16String(),
        Decimals: reader.ReadByte(),
        RangeMin: reader.ReadSingle(),
        RangeMax: reader.ReadSingle());

    /// <summary>Writes it as <see cref="Read"/> reads it.</summary>
    internal void Write(PacketWriter writer)
    {
        writer.WriteByte(Key);
        RecordObject.WriteHeader<ItemOptionDef>(writer, ObjectKey);
        writer.WriteByte(Type);
        writer.WriteUtf16String(Text);
        writer.WriteByte(Decimals);
        writer.WriteSingle(RangeMin);
        writer.WriteSingle(RangeMax);
    }
}
