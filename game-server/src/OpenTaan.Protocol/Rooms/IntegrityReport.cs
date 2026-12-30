namespace OpenTaan.Protocol.Rooms;

/// <summary>
/// A report the client makes on its own code, sent at the end of each request to create,
/// enter or quick-join a room, and of each shot.
/// </summary>
/// <remarks>
/// <para>
/// The client fills it in itself, from a number it draws at random and values derived
/// from that number. Checking it would need data from the client's own files, which this
/// repository does not hold, so it is read and kept, never checked.
/// </para>
/// <para>
/// A client with nothing to report sets only the first nine bytes; the last twelve are
/// whatever its memory held, so they differ from one request to the next.
/// </para>
/// </remarks>
/// <param name="Nonce">The number the client drew.</param>
/// <param name="Seal">A value the client derives from <see cref="Nonce"/>.</param>
/// <param name="Verdict">What the client found, encoded against <see cref="Nonce"/>.</param>
/// <param name="FailedBlock">The block of its code that failed the check, encoded against <see cref="Nonce"/>. Set only when the client has something to report.</param>
/// <param name="ExpectedChecksum">The checksum the block should have, encoded and set in the same way.</param>
/// <param name="ActualChecksum">The checksum the block has, encoded and set in the same way.</param>
public readonly record struct IntegrityReport(uint Nonce, uint Seal, byte Verdict, uint FailedBlock, uint ExpectedChecksum, uint ActualChecksum)
{
    /// <summary>Bytes it occupies.</summary>
    internal const int Size = (5 * sizeof(uint)) + sizeof(byte);

    internal static IntegrityReport ReadFrom(ref PacketReader reader) =>
        new(reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadByte(), reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt32());

    internal void WriteTo(PacketWriter writer)
    {
        writer.WriteUInt32(Nonce);
        writer.WriteUInt32(Seal);
        writer.WriteByte(Verdict);
        writer.WriteUInt32(FailedBlock);
        writer.WriteUInt32(ExpectedChecksum);
        writer.WriteUInt32(ActualChecksum);
    }
}
