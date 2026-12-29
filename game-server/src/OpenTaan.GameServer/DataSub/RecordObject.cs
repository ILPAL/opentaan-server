using OpenTaan.Protocol;

namespace OpenTaan.GameServer.DataSub;

/// <summary>
/// How the client's tables write a record that is an object of a class the client
/// registers: a marker that a new object starts, the class's registry id, and the key the
/// record stream gives the object, then the object's fields.
/// </summary>
/// <remarks>
/// In place of a new object, the client's reader also takes a different marker and the key
/// of an object the stream holds already: an <see cref="ObjectPlace{T}"/> is either. A table
/// that holds only new objects in a place reads it with <see cref="ReadHeader{T}"/>, which
/// refuses the other.
/// </remarks>
internal static class RecordObject
{
    /// <summary>The bytes a header takes.</summary>
    public const int HeaderSize = sizeof(ushort) + sizeof(uint) + sizeof(ushort);

    /// <summary>The fewest bytes a place takes: one that names an object written before it.</summary>
    public const int SmallestPlace = sizeof(ushort) + sizeof(ushort);

    private const ushort NewObject = 0x47AA;
    private const ushort ObjectReadBefore = 0x47BB;

    /// <summary>Reads the header of a new object of the class <typeparamref name="T"/>.</summary>
    /// <returns>The key the record stream gives the object.</returns>
    public static ushort ReadHeader<T>(ref PacketReader reader)
        where T : class
    {
        if (ReadClass(ref reader) != WireIdentity<T>.RegistryId)
        {
            reader.Fail(PacketError.WrongRegistryId);
        }

        return reader.ReadUInt16();
    }

    /// <summary>
    /// Reads the start of the header of a new object, of a class the caller then checks
    /// before it reads the object's key: the marker, and the class's registry id.
    /// </summary>
    /// <returns>The registry id of the object's class.</returns>
    public static uint ReadClass(ref PacketReader reader)
    {
        var marker = reader.ReadUInt16();
        if (reader.Error == PacketError.None && marker != NewObject)
        {
            reader.Fail(marker == ObjectReadBefore ? PacketError.Unsupported : PacketError.UnexpectedValue);
        }

        return reader.ReadUInt32();
    }

    /// <summary>
    /// Reads a place that holds an object of the class <typeparamref name="T"/>: a new one,
    /// whose fields <paramref name="readFields"/> reads, or the key of one written before.
    /// </summary>
    public static ObjectPlace<T> ReadPlace<T>(ref PacketReader reader, ElementReader<T> readFields)
        where T : class
    {
        var marker = reader.ReadUInt16();
        if (reader.Error == PacketError.None && marker == ObjectReadBefore)
        {
            return new ObjectPlace<T>(reader.ReadUInt16(), Written: null);
        }

        if (reader.Error == PacketError.None && marker != NewObject)
        {
            reader.Fail(PacketError.UnexpectedValue);
        }

        reader.ExpectRegistryId(WireIdentity<T>.RegistryId);
        var objectKey = reader.ReadUInt16();
        return new ObjectPlace<T>(objectKey, reader.Error == PacketError.None ? readFields(ref reader) : null);
    }

    /// <summary>Writes <paramref name="place"/> as <see cref="ReadPlace{T}"/> reads it, a new object's fields by <paramref name="writeFields"/>.</summary>
    public static void WritePlace<T>(PacketWriter writer, ObjectPlace<T> place, Action<PacketWriter, T> writeFields)
        where T : class
    {
        if (place.Written is null)
        {
            writer.WriteUInt16(ObjectReadBefore);
            writer.WriteUInt16(place.ObjectKey);
            return;
        }

        WriteHeader<T>(writer, place.ObjectKey);
        writeFields(writer, place.Written);
    }

    /// <summary>Whether <paramref name="header"/> starts a new object of the class <typeparamref name="T"/>.</summary>
    public static bool Starts<T>(ReadOnlySpan<byte> header)
        where T : class
    {
        var reader = new PacketReader(header);
        ReadHeader<T>(ref reader);
        return reader.Error == PacketError.None;
    }

    /// <summary>Writes the header of a new object of the class <typeparamref name="T"/>.</summary>
    public static void WriteHeader<T>(PacketWriter writer, ushort objectKey)
        where T : class => WriteHeader(writer, WireIdentity<T>.RegistryId, objectKey);

    /// <summary>Writes the header of a new object of the class whose registry id is <paramref name="registryId"/>.</summary>
    public static void WriteHeader(PacketWriter writer, uint registryId, ushort objectKey)
    {
        writer.WriteUInt16(NewObject);
        writer.WriteUInt32(registryId);
        writer.WriteUInt16(objectKey);
    }

    /// <summary>What a reader that stopped at <paramref name="offset"/> of the records with <paramref name="error"/> found.</summary>
    public static string Describe(PacketError error, int offset) => error switch
    {
        PacketError.Truncated => $"the field at byte {offset} runs past their end",
        PacketError.CountOutOfRange => $"the count or length that ends at byte {offset} is larger than the rest of them could hold",
        PacketError.InvalidText => $"the text that ends at byte {offset} is not valid UTF-16",
        PacketError.WrongRegistryId => $"the record before byte {offset} is of a class the table does not hold there",
        PacketError.Unsupported => $"the record before byte {offset} names an object read before it, where the table holds only a new one",
        PacketError.TrailingBytes => $"bytes follow their last record, from byte {offset}",
        _ => $"the record before byte {offset} does not start as an object does",
    };
}
