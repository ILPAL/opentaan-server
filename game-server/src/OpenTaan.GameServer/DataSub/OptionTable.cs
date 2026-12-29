using System.Buffers;
using System.Buffers.Binary;
using OpenTaan.Protocol;

namespace OpenTaan.GameServer.DataSub;

/// <summary>An option group of the client's item option table, filed under a key.</summary>
/// <param name="Key">The key the table files the group under.</param>
/// <param name="ObjectKey">The key the record stream gives the group.</param>
/// <param name="Group">The group.</param>
public sealed record OptionGroupEntry(uint Key, ushort ObjectKey, ItemOptionGroupDef Group)
{
    /// <summary>The fewest bytes one takes in the table: with no entries.</summary>
    internal const int MinimumSize = sizeof(uint) + RecordObject.HeaderSize + sizeof(uint);

    /// <summary>Reads one, from its key in the table to its last entry.</summary>
    internal static OptionGroupEntry Read(ref PacketReader reader) => new(
        Key: reader.ReadUInt32(),
        ObjectKey: RecordObject.ReadHeader<ItemOptionGroupDef>(ref reader),
        Group: ItemOptionGroupDef.Read(ref reader));

    /// <summary>Writes it as <see cref="Read"/> reads it.</summary>
    internal void Write(PacketWriter writer)
    {
        writer.WriteUInt32(Key);
        RecordObject.WriteHeader<ItemOptionGroupDef>(writer, ObjectKey);
        Group.Write(writer);
    }
}

/// <summary>
/// The client's item option table, every field of every record kept: what the client says of
/// each ability an item can have, the groups abilities come in, and what wearing a set of
/// clothes gives.
/// </summary>
/// <remarks>
/// <para>
/// The records are three maps, each a 32-bit count and then its entries, a key and a new
/// object: the abilities and the sets under 8-bit keys, and the groups between them under
/// 32-bit ones. Reading them and writing them again gives the same bytes.
/// </para>
/// <para>
/// The table is told from others by its content: the first ability must be an object of the
/// client's item option class. One that holds no abilities is read as one.
/// </para>
/// </remarks>
/// <param name="options">The abilities, in order.</param>
/// <param name="groups">The groups, in order.</param>
/// <param name="sets">The sets, in order.</param>
public sealed class OptionTable(IReadOnlyList<ItemOptionDef> options, IReadOnlyList<OptionGroupEntry> groups, IReadOnlyList<OptionSetDef> sets)
{
    /// <summary>The table, as a refusal names it.</summary>
    internal const string Name = "the client's item option table";

    /// <summary>The abilities, in order.</summary>
    public IReadOnlyList<ItemOptionDef> Options { get; } = options ?? throw new ArgumentNullException(nameof(options));

    /// <summary>The groups, in order.</summary>
    public IReadOnlyList<OptionGroupEntry> Groups { get; } = groups ?? throw new ArgumentNullException(nameof(groups));

    /// <summary>The sets, in order.</summary>
    public IReadOnlyList<OptionSetDef> Sets { get; } = sets ?? throw new ArgumentNullException(nameof(sets));

    /// <summary>The table a refusal leaves: it holds nothing.</summary>
    internal static OptionTable Empty { get; } = new([], [], []);

    /// <summary>Reads the table from its records, all of them: anything after the last one is refused.</summary>
    /// <param name="records">The records, as the client's own file holds them once taken out of it.</param>
    /// <param name="table">The table, or an empty one when the records are refused.</param>
    /// <returns>Why the records are refused, or null when they are not.</returns>
    public static string? TryRead(ReadOnlySpan<byte> records, out OptionTable table)
    {
        table = Empty;
        if (!Holds(records))
        {
            return ClientTables.NotHeld(Name, records);
        }

        var reader = new PacketReader(records);
        var options = reader.ReadList(ItemOptionDef.MinimumSize, ItemOptionDef.Read);
        var groups = reader.ReadList(OptionGroupEntry.MinimumSize, OptionGroupEntry.Read);
        var sets = reader.ReadList(OptionSetDef.MinimumSize, OptionSetDef.Read);
        var error = reader.Error != PacketError.None ? reader.Error
            : reader.Remaining != 0 ? PacketError.TrailingBytes
            : PacketError.None;
        if (error != PacketError.None)
        {
            return $"its records cannot be read as {Name}: {RecordObject.Describe(error, records.Length - reader.Remaining)}";
        }

        table = new OptionTable(options, groups, sets);
        return null;
    }

    /// <summary>
    /// Reads what the server uses of the table, its sets, from a file of it in any
    /// <see cref="ClientDataFormat"/>: the client's own, its XML, or the JSON of the sets.
    /// </summary>
    /// <param name="file">The whole file.</param>
    /// <param name="sets">The sets, or none when the file is refused.</param>
    /// <returns>Why the file is refused, or null when it is not.</returns>
    /// <seealso cref="ToDefinitions"/>
    public static string? TryReadDefinitions(ReadOnlySpan<byte> file, out IReadOnlyList<OptionSetDefinition> sets)
    {
        sets = [];
        OptionTable table;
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
                if (OptionTableXml.TryRead(file, out table, out _) is { } xmlProblem)
                {
                    return xmlProblem;
                }

                break;
            case ClientDataFormat.Json:
                return OptionTableJson.TryRead(file, out sets);
            default:
                return ClientDataFile.InNoFormat;
        }

        sets = table.ToDefinitions();
        return null;
    }

    /// <summary>The sets as this server uses them, in order, each under the key the client finds it by.</summary>
    public IReadOnlyList<OptionSetDefinition> ToDefinitions() =>
    [
        .. Sets.Select(set => new OptionSetDefinition(
            (ItemCategory)set.Key,
            [.. set.Abilities.Select(ability => new OptionSetBonus(ability.Type, ability.Value))])),
    ];

    /// <summary>The table's records, as the client's own file holds them.</summary>
    public byte[] ToRecords()
    {
        var destination = new ArrayBufferWriter<byte>();
        var writer = new PacketWriter(destination);
        writer.WriteList(Options, static (writer, option) => option.Write(writer));
        writer.WriteList(Groups, static (writer, group) => group.Write(writer));
        writer.WriteList(Sets, static (writer, set) => set.Write(writer));
        return destination.WrittenSpan.ToArray();
    }

    // The count, then either no abilities or a first one after its key.
    internal static bool Holds(ReadOnlySpan<byte> records)
    {
        const int FirstHeader = sizeof(uint) + sizeof(byte);
        return (records.Length >= sizeof(uint) && BinaryPrimitives.ReadUInt32LittleEndian(records) == 0)
            || (records.Length >= FirstHeader && RecordObject.Starts<ItemOptionDef>(records[FirstHeader..]));
    }
}
