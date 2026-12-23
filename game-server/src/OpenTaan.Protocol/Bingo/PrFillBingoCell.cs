using System.Buffers;

namespace OpenTaan.Protocol.Bingo;

/// <summary>The answer to a <see cref="PqFillBingoCell"/>: the card as it is now, or that nothing was filled.</summary>
/// <remarks>
/// The client replaces the card's cells with these, and nothing else of the card. It then
/// counts the materials left in the inventories it has, so an inventory the fill changed is
/// sent before this answer.
/// </remarks>
/// <param name="CharacterSlot">The account's place in the login, whose character this is.</param>
/// <param name="Position">The position of the cell that was filled, which the client animates, or 0 when the fill is refused.</param>
/// <param name="Card">The card with the cell filled, or null when the fill is refused.</param>
[WireClass("PrFillBingoCell")]
public sealed record PrFillBingoCell(byte CharacterSlot, byte Position, BingoCardDetail? Card) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PrFillBingoCell>.RegistryId;

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    public static PacketReadResult<PrFillBingoCell> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var characterSlot = reader.ReadByte();
        var refused = reader.ReadBoolean();
        var position = reader.ReadByte();
        var card = refused ? null : BingoCardDetail.ReadFrom(ref reader);
        return reader.Finish(new PrFillBingoCell(characterSlot, position, card));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(CharacterSlot);
        writer.WriteBoolean(Card is null);
        writer.WriteByte(Position);
        Card?.WriteTo(writer);
    }
}
