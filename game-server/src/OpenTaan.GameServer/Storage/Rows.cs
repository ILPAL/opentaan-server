using Npgsql;
using OpenTaan.Protocol.Items;

namespace OpenTaan.GameServer.Storage;

/// <summary>Reading and writing the values of rows in the shape this server holds them.</summary>
internal static class Rows
{
    /// <summary>A parameter for the next placeholder, <c>$1</c>, <c>$2</c> and on, in order.</summary>
    public static NpgsqlCommand With(this NpgsqlCommand command, object value)
    {
        command.Parameters.Add(new NpgsqlParameter { Value = value });
        return command;
    }

    /// <summary>
    /// A 32-bit unsigned value, as the client is sent it, from a <c>BIGINT</c> column.
    /// The schema checks every such column fits, so a value that does not is a row no
    /// migration allowed.
    /// </summary>
    public static uint Unsigned(this NpgsqlDataReader reader, int column)
    {
        var value = reader.GetInt64(column);
        return value is >= 0 and <= uint.MaxValue
            ? (uint)value
            : throw new InvalidDataException($"Column {reader.GetName(column)} holds {value}, which no field of the client can carry");
    }

    /// <summary>A 16-bit unsigned value, as the client is sent it, from an <c>INTEGER</c> column the schema checks the same way.</summary>
    public static ushort UnsignedShort(this NpgsqlDataReader reader, int column)
    {
        var value = reader.GetInt32(column);
        return value is >= 0 and <= ushort.MaxValue
            ? (ushort)value
            : throw new InvalidDataException($"Column {reader.GetName(column)} holds {value}, which no field of the client can carry");
    }

    /// <summary>
    /// An item's own abilities, from the column of what each changes and the one of by how
    /// much, which the schema checks are as long as each other; null where they are.
    /// </summary>
    public static OptionList? Options(this NpgsqlDataReader reader, int typesColumn, int valuesColumn)
    {
        if (reader.IsDBNull(typesColumn))
        {
            return null;
        }

        var types = reader.GetFieldValue<short[]>(typesColumn);
        var values = reader.GetFieldValue<float[]>(valuesColumn);
        return new OptionList([.. types.Zip(values, (type, value) => new ItemOption(checked((byte)type), value))]);
    }

    /// <summary>What each of <paramref name="options"/> changes, for the column <see cref="Options"/> reads it from.</summary>
    public static object OptionTypes(OptionList? options) =>
        options is null ? DBNull.Value : options.Options.Select(option => (short)option.Type).ToArray();

    /// <summary>By how much each of <paramref name="options"/> changes it, for the column <see cref="Options"/> reads it from.</summary>
    public static object OptionValues(OptionList? options) =>
        options is null ? DBNull.Value : options.Options.Select(option => option.Value).ToArray();
}
