using System.Buffers;
using System.Buffers.Binary;
using OpenTaan.Protocol;

namespace OpenTaan.GameServer.DataSub;

/// <summary>
/// The client's item drop table, every field of every record kept: the item definitions,
/// then the rows the client draws the items of boxes and bonuses from.
/// </summary>
/// <remarks>
/// <para>
/// The records: a 32-bit count of definitions, each a 16-bit key and then a
/// <see cref="GameItemDef"/> object, then a 32-bit count of <see cref="ItemDropRow"/>s.
/// Reading them and writing them again gives the same bytes.
/// </para>
/// <para>
/// The table is told from others by its content: the first definition must be an object of
/// the client's item definition class. One that holds no definitions is read as one.
/// </para>
/// </remarks>
/// <param name="items">The item definitions, in order.</param>
/// <param name="drops">The rows, in order.</param>
public sealed class ItemDropTable(IReadOnlyList<GameItemDef> items, IReadOnlyList<ItemDropRow> drops)
{
    private const string NotThisTable = "it does not hold the client's item drop table: its first record is not one of the table's item definitions";

    /// <summary>The item definitions, in order.</summary>
    public IReadOnlyList<GameItemDef> Items { get; } = items ?? throw new ArgumentNullException(nameof(items));

    /// <summary>The rows, in order.</summary>
    public IReadOnlyList<ItemDropRow> Drops { get; } = drops ?? throw new ArgumentNullException(nameof(drops));

    /// <summary>Reads the table from its records, all of them: anything after the last one is refused.</summary>
    /// <param name="records">The records, as the client's own file holds them once taken out of it.</param>
    /// <param name="table">The table, or an empty one when the records are refused.</param>
    /// <returns>Why the records are refused, or null when they are not.</returns>
    public static string? TryRead(ReadOnlySpan<byte> records, out ItemDropTable table)
    {
        table = new ItemDropTable([], []);
        if (!Holds(records))
        {
            return NotThisTable;
        }

        var reader = new PacketReader(records);
        var items = reader.ReadList(GameItemDef.MinimumSize, GameItemDef.Read);
        var drops = reader.ReadList(ItemDropRow.Size, ItemDropRow.Read);
        var error = reader.Error != PacketError.None ? reader.Error
            : reader.Remaining != 0 ? PacketError.TrailingBytes
            : PacketError.None;
        if (error != PacketError.None)
        {
            return $"its records cannot be read as the client's item drop table: {RecordObject.Describe(error, records.Length - reader.Remaining)}";
        }

        table = new ItemDropTable(items, drops);
        return null;
    }

    /// <summary>
    /// Reads the rows of the table from a file in any <see cref="ClientDataFormat"/>: the
    /// client's own, its XML, or the JSON of the rows alone.
    /// </summary>
    /// <param name="file">The whole file.</param>
    /// <param name="drops">The rows, or none when the file is refused.</param>
    /// <returns>Why the file is refused, or null when it is not.</returns>
    public static string? TryReadDrops(ReadOnlySpan<byte> file, out IReadOnlyList<ItemDropRow> drops)
    {
        drops = [];
        ItemDropTable table;
        switch (ClientDataFile.FormatOf(file))
        {
            case ClientDataFormat.Original:
                var problem = OriginalFile.TryRead(file, out var records, out _);
                if (problem is not null || (problem = TryRead(records, out table)) is not null)
                {
                    return problem;
                }

                break;
            case ClientDataFormat.Xml:
                if (ItemDropTableXml.TryRead(file, out table, out _) is { } xmlProblem)
                {
                    return xmlProblem;
                }

                break;
            case ClientDataFormat.Json:
                return ItemDropTableJson.TryRead(file, out drops);
            default:
                return "it is not the client's own file, nor XML, nor JSON";
        }

        drops = table.Drops;
        return null;
    }

    /// <summary>The table's records, as the client's own file holds them.</summary>
    public byte[] ToRecords()
    {
        var destination = new ArrayBufferWriter<byte>();
        var writer = new PacketWriter(destination);
        writer.WriteList(Items, static (writer, item) => item.Write(writer));
        writer.WriteList(Drops, static (writer, row) => row.Write(writer));
        return destination.WrittenSpan.ToArray();
    }

    // The count, then either no definitions or a first one of the right class after its key.
    private static bool Holds(ReadOnlySpan<byte> records)
    {
        const int FirstHeader = sizeof(uint) + sizeof(ushort);
        return (records.Length >= sizeof(uint) && BinaryPrimitives.ReadUInt32LittleEndian(records) == 0)
            || (records.Length >= FirstHeader && RecordObject.Starts<GameItemDef>(records[FirstHeader..]));
    }
}
