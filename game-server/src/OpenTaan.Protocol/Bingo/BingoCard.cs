namespace OpenTaan.Protocol.Bingo;

/// <summary>A bingo card a character owns, and which of the client's cards it is.</summary>
/// <param name="CardId">The server's id for this card, which the client sends back to name it.</param>
/// <param name="CardDefId">Which card of the client's own card table it is: its title, picture, size and the lines that complete it.</param>
[WireClass("BingoCard")]
public sealed record BingoCard(uint CardId, uint CardDefId)
{
    /// <summary>Bytes one occupies.</summary>
    internal const int Size = 3 * sizeof(uint);

    /// <summary>The id that leads it, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<BingoCard>.RegistryId;

    internal static BingoCard ReadFrom(ref PacketReader reader)
    {
        reader.ExpectRegistryId(RegistryId);
        return new BingoCard(reader.ReadUInt32(), reader.ReadUInt32());
    }

    internal void WriteTo(PacketWriter writer)
    {
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32(CardId);
        writer.WriteUInt32(CardDefId);
    }
}
