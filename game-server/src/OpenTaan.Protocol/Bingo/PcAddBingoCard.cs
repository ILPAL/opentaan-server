using System.Buffers;

namespace OpenTaan.Protocol.Bingo;

/// <summary>Gives a character one more bingo card, after those it has.</summary>
/// <param name="CharacterSlot">The account's place in the login, whose character this is.</param>
/// <param name="Card">The card.</param>
/// <param name="Detail">What is on it.</param>
[WireClass("PcAddBingoCard")]
public sealed record PcAddBingoCard(byte CharacterSlot, BingoCard Card, BingoCardDetail Detail) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PcAddBingoCard>.RegistryId;

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    public static PacketReadResult<PcAddBingoCard> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var characterSlot = reader.ReadByte();
        var card = BingoCard.ReadFrom(ref reader);
        var detail = BingoCardDetail.ReadFrom(ref reader);
        return reader.Finish(new PcAddBingoCard(characterSlot, card, detail));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(CharacterSlot);
        Card.WriteTo(writer);
        Detail.WriteTo(writer);
    }
}
