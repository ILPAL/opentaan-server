using OpenTaan.Protocol;

namespace OpenTaan.GameServer.DataSub;

/// <summary>
/// An option group of the client's item table or of its item option table, every field of it
/// kept: abilities an item can have, or none. An item holds its option groups in order.
/// </summary>
/// <param name="Entries">Its entries, in order.</param>
[WireClass("ItemOptionGroupDef")]
public sealed record ItemOptionGroupDef(IReadOnlyList<ItemOptionGroupEntry> Entries)
{
    /// <summary>Reads its fields.</summary>
    internal static ItemOptionGroupDef Read(ref PacketReader reader) =>
        new(reader.ReadList(ItemOptionGroupEntry.Size, ItemOptionGroupEntry.Read));

    /// <summary>Writes its fields as <see cref="Read"/> reads them.</summary>
    internal void Write(PacketWriter writer) => writer.WriteList(Entries, static (writer, entry) => entry.Write(writer));
}

/// <summary>An entry of an <see cref="ItemOptionGroupDef"/>, named by where the client keeps each field.</summary>
/// <param name="Field00">What the ability changes.</param>
/// <param name="Field04">Its value at its weakest: in the client's table, the bits of a 32-bit floating-point number, such as 5.</param>
/// <param name="Field08">Its value at its strongest: in the client's table, the bits of a 32-bit floating-point number, such as 12.</param>
public sealed record ItemOptionGroupEntry(byte Field00, uint Field04, uint Field08)
{
    /// <summary>The bytes one takes.</summary>
    internal const int Size = sizeof(byte) + (2 * sizeof(uint));

    /// <summary>Reads one.</summary>
    internal static ItemOptionGroupEntry Read(ref PacketReader reader) =>
        new(reader.ReadByte(), reader.ReadUInt32(), reader.ReadUInt32());

    /// <summary>Writes it as <see cref="Read"/> reads it.</summary>
    internal void Write(PacketWriter writer)
    {
        writer.WriteByte(Field00);
        writer.WriteUInt32(Field04);
        writer.WriteUInt32(Field08);
    }
}
