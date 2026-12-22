using OpenTaan.Protocol;

namespace OpenTaan.GameServer.DataSub;

/// <summary>
/// How the client's tables write a record that is an object of a class the client
/// registers: a marker that a new object starts, the class's registry id, and the key the
/// record stream gives the object, then the object's fields.
/// </summary>
/// <remarks>
/// The client's reader also takes, in place of a new object, a different marker and the key
/// of an object the stream holds already. The client's tables never write one, and these
/// readers refuse it.
/// </remarks>
internal static class RecordObject
{
    /// <summary>The bytes a header takes.</summary>
    public const int HeaderSize = sizeof(ushort) + sizeof(uint) + sizeof(ushort);

    private const ushort NewObject = 0x47AA;
    private const ushort ObjectReadBefore = 0x47BB;

    /// <summary>Reads the header of a new object of the class <typeparamref name="T"/>.</summary>
    /// <returns>The key the record stream gives the object.</returns>
    public static ushort ReadHeader<T>(ref PacketReader reader)
        where T : class
    {
        var marker = reader.ReadUInt16();
        if (reader.Error == PacketError.None && marker != NewObject)
        {
            reader.Fail(marker == ObjectReadBefore ? PacketError.Unsupported : PacketError.UnexpectedValue);
        }

        reader.ExpectRegistryId(WireIdentity<T>.RegistryId);
        return reader.ReadUInt16();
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
        where T : class
    {
        writer.WriteUInt16(NewObject);
        writer.WriteUInt32(WireIdentity<T>.RegistryId);
        writer.WriteUInt16(objectKey);
    }

    /// <summary>What a reader that stopped at <paramref name="offset"/> of the records with <paramref name="error"/> found.</summary>
    public static string Describe(PacketError error, int offset) => error switch
    {
        PacketError.Truncated => $"they end at byte {offset}, before their last record does",
        PacketError.CountOutOfRange => $"the count or length at byte {offset} is larger than the rest of them could hold",
        PacketError.InvalidText => $"the text at byte {offset} is not valid UTF-16",
        PacketError.WrongRegistryId => $"the record before byte {offset} is of a class the table does not hold there",
        PacketError.Unsupported => $"the record before byte {offset} names an object read before it, which the client's tables never do",
        PacketError.TrailingBytes => $"bytes follow their last record, from byte {offset}",
        _ => $"the record before byte {offset} does not start as an object does",
    };
}
