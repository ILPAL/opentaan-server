using OpenTaan.Protocol;

namespace OpenTaan.GameServer.DataSub;

/// <summary>
/// A set of the client's item option table, every field of it kept: the abilities that
/// wearing enough clothes of one category gives.
/// </summary>
/// <param name="Key">The key the table files the set under, which the client finds it by: see <see cref="ItemCategory"/>.</param>
/// <param name="ObjectKey">The key the record stream gives it.</param>
/// <param name="Abilities">Its abilities, in the order a character comes to have them.</param>
[WireClass("OptionList")]
public sealed record OptionSetDef(byte Key, ushort ObjectKey, IReadOnlyList<OptionSetAbility> Abilities)
{
    /// <summary>The fewest bytes one takes in the table: with no abilities.</summary>
    internal const int MinimumSize = sizeof(byte) + RecordObject.HeaderSize + sizeof(uint);

    /// <summary>Reads one, from its key in the table to its last ability.</summary>
    internal static OptionSetDef Read(ref PacketReader reader) => new(
        Key: reader.ReadByte(),
        ObjectKey: RecordObject.ReadHeader<OptionSetDef>(ref reader),
        Abilities: reader.ReadList(OptionSetAbility.Size, OptionSetAbility.Read));

    /// <summary>Writes it as <see cref="Read"/> reads it.</summary>
    internal void Write(PacketWriter writer)
    {
        writer.WriteByte(Key);
        RecordObject.WriteHeader<OptionSetDef>(writer, ObjectKey);
        writer.WriteList(Abilities, static (writer, ability) => ability.Write(writer));
    }
}

/// <summary>An ability of an <see cref="OptionSetDef"/>, every field of it kept.</summary>
/// <param name="ObjectKey">The key the record stream gives it.</param>
/// <param name="Type">What it changes.</param>
/// <param name="Field09">An 8-bit field.</param>
/// <param name="Value">By how much.</param>
[WireClass("IoAbility")]
public sealed record OptionSetAbility(ushort ObjectKey, byte Type, byte Field09, float Value)
{
    /// <summary>The bytes one takes in the table.</summary>
    internal const int Size = RecordObject.HeaderSize + (2 * sizeof(byte)) + sizeof(float);

    /// <summary>Reads one.</summary>
    internal static OptionSetAbility Read(ref PacketReader reader) => new(
        ObjectKey: RecordObject.ReadHeader<OptionSetAbility>(ref reader),
        Type: reader.ReadByte(),
        Field09: reader.ReadByte(),
        Value: reader.ReadSingle());

    /// <summary>Writes it as <see cref="Read"/> reads it.</summary>
    internal void Write(PacketWriter writer)
    {
        RecordObject.WriteHeader<OptionSetAbility>(writer, ObjectKey);
        writer.WriteByte(Type);
        writer.WriteByte(Field09);
        writer.WriteSingle(Value);
    }
}
