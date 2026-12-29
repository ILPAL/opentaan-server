using System.Buffers;
using OpenTaan.Protocol.Data;

namespace OpenTaan.Protocol.Bingo;

/// <summary>Every bingo card a character has, in place of those the client held for it.</summary>
/// <remarks>The cards travel as they are, and what is on them in an envelope after them.</remarks>
/// <param name="CharacterSlot">The account's place in the login, whose character this is.</param>
/// <param name="Cards">The cards, in the order the client lists them.</param>
/// <param name="Details">What is on each of them.</param>
[WireClass("PcSetBingoCardList")]
public sealed record PcSetBingoCardList(byte CharacterSlot, IReadOnlyList<BingoCard> Cards, IReadOnlyList<BingoCardDetail> Details) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PcSetBingoCardList>.RegistryId;

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    public static PacketReadResult<PcSetBingoCardList> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var characterSlot = reader.ReadByte();
        var cards = reader.ReadList(BingoCard.Size, BingoCard.ReadFrom);
        var envelope = reader.ReadCountedBytes();
        if (reader.Error != PacketError.None)
        {
            return new(null, reader.Error);
        }

        var error = DataEnvelope.TryUnwrap(envelope, ushort.MaxValue, out var contents);
        if (error != PacketError.None)
        {
            return new(null, error);
        }

        var list = new PacketReader(contents);
        var details = list.ReadList(BingoCardDetail.MinimumSize, BingoCardDetail.ReadFrom);
        reader.Fail(list.Error);
        if (list.Remaining != 0)
        {
            reader.Fail(PacketError.TrailingBytes);
        }

        return reader.Finish(new PcSetBingoCardList(characterSlot, cards, details));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var contents = new ArrayBufferWriter<byte>();
        new PacketWriter(contents).WriteList(Details, static (list, detail) => detail.WriteTo(list));

        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(CharacterSlot);
        writer.WriteList(Cards, static (list, card) => card.WriteTo(list));
        writer.WriteCountedBytes(DataEnvelope.Wrap(contents.WrittenSpan));
    }
}
