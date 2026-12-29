using System.Buffers.Binary;
using OpenTaan.Protocol;
using OpenTaan.Protocol.Data;

namespace OpenTaan.GameServer.DataSub;

/// <summary>
/// The client's own file of data: the size of the rest of the file, then a
/// <see cref="DataEnvelope"/> of the records.
/// </summary>
/// <remarks>
/// Taking the records out and putting them back keeps the records byte for byte, and keeps
/// how the envelope wraps them, though compressed bytes may come out differently: the client
/// reads the same records from either.
/// </remarks>
public static class OriginalFile
{
    private const int SizeField = sizeof(uint);

    /// <summary>Whether <paramref name="file"/> starts as the client's own files do: the size of the rest of it, then an envelope.</summary>
    public static bool Holds(ReadOnlySpan<byte> file) =>
        file.Length > SizeField
        && BinaryPrimitives.ReadUInt32LittleEndian(file) == (uint)(file.Length - SizeField)
        && file[SizeField] == DataEnvelope.Signature;

    /// <summary>Takes the records out of the client's own file.</summary>
    /// <param name="file">The whole file.</param>
    /// <param name="records">The records, or empty when the file is refused.</param>
    /// <param name="wrapping">How the file wraps them, which <see cref="Write"/> takes to wrap them so again.</param>
    /// <returns>Why the file is refused, or null when it is not.</returns>
    public static string? TryRead(ReadOnlySpan<byte> file, out byte[] records, out EnvelopeWrapping wrapping)
    {
        if (!Holds(file))
        {
            records = [];
            wrapping = default;
            return "it does not start as the client's own files do, with the size of the rest of it and then an envelope";
        }

        return DataEnvelope.TryUnwrap(file[SizeField..], ClientDataFile.MaximumSize, out records, out wrapping) switch
        {
            PacketError.None => null,
            PacketError.Truncated => "its envelope ends before its header does",
            PacketError.CountOutOfRange => $"its records are larger than {ClientDataFile.MaximumSize} bytes",
            _ => "its envelope cannot be opened: it is damaged, or its checksum does not match its records",
        };
    }

    /// <summary>The client's own file of <paramref name="records"/>, wrapped as <paramref name="wrapping"/> says.</summary>
    public static byte[] Write(ReadOnlySpan<byte> records, EnvelopeWrapping wrapping)
    {
        var envelope = DataEnvelope.Wrap(records, wrapping.Compressed, wrapping.ScrambleKey);
        var file = new byte[SizeField + envelope.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(file, (uint)envelope.Length);
        envelope.CopyTo(file, SizeField);
        return file;
    }
}
