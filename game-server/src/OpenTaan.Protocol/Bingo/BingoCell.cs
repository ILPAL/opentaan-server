namespace OpenTaan.Protocol.Bingo;

/// <summary>One cell of a bingo card a character owns, as it is now.</summary>
/// <param name="CellUid">The server's id for this cell, which the client sends back to name it.</param>
/// <param name="Position">Where it is on the card, row by row, from 1, where the client's card table counts from 0.</param>
/// <param name="ObjectiveId">What the client's card table asks for in it, by the id the table gives it, or 0 for a free cell.</param>
/// <param name="MaterialItemId">The item that fills it, or 0 for a free cell.</param>
/// <param name="Required">How many of the item fill it.</param>
/// <param name="Progress">How many are in it.</param>
/// <param name="IsFilled">Whether it is full. The client counts a line and draws a free cell's picture by it.</param>
[WireClass("BingoCell")]
public sealed record BingoCell(ulong CellUid, byte Position, uint ObjectiveId, uint MaterialItemId, byte Required, byte Progress, bool IsFilled)
{
    /// <summary>Bytes one occupies.</summary>
    internal const int Size = sizeof(uint) + sizeof(ulong) + sizeof(byte) + (2 * sizeof(uint)) + (3 * sizeof(byte));

    /// <summary>The id that leads it, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<BingoCell>.RegistryId;

    internal static BingoCell ReadFrom(ref PacketReader reader)
    {
        reader.ExpectRegistryId(RegistryId);
        return new BingoCell(
            reader.ReadUInt64(),
            reader.ReadByte(),
            reader.ReadUInt32(),
            reader.ReadUInt32(),
            reader.ReadByte(),
            reader.ReadByte(),
            reader.ReadBoolean());
    }

    internal void WriteTo(PacketWriter writer)
    {
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt64(CellUid);
        writer.WriteByte(Position);
        writer.WriteUInt32(ObjectiveId);
        writer.WriteUInt32(MaterialItemId);
        writer.WriteByte(Required);
        writer.WriteByte(Progress);
        writer.WriteBoolean(IsFilled);
    }
}
