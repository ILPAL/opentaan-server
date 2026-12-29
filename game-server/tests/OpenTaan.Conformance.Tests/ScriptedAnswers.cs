using System.Buffers;
using System.Buffers.Binary;
using OpenTaan.Protocol;
using OpenTaan.Protocol.Bingo;
using OpenTaan.Protocol.Data;

namespace OpenTaan.Tests.Conformance;

/// <summary>Recorded answers that hold an object the client does not read there, and the answers it does read in their place.</summary>
/// <remarks>
/// The server the reference sessions were recorded from put a card's whole definition, as
/// the client's card table has it, where the client reads the reward the card gives. The
/// client shows that object as a reward once the card is complete. So a recorded list of
/// cards is replayed with the definition's reward in the definition's place, everything
/// else as recorded, and checked to be refused as recorded.
/// </remarks>
internal static class ScriptedAnswers
{
    private static readonly uint DefinitionId = RegistryIds.Of("BingoCardDef");

    /// <summary>Whether <paramref name="recorded"/> holds an object the client does not read there.</summary>
    public static bool IsScripted(byte[] recorded) => BinaryPrimitives.ReadUInt32LittleEndian(recorded) == PcSetBingoCardList.RegistryId;

    /// <summary><paramref name="recorded"/> as the client reads it: unchanged, unless it holds an object the client does not read there.</summary>
    public static byte[] AsTheClientReadsIt(byte[] recorded)
    {
        if (!IsScripted(recorded))
        {
            return recorded;
        }

        // The id, the slot, and the cards, each its id and two numbers; then the envelope.
        var reader = new PacketReader(recorded);
        reader.ReadUInt32();
        reader.ReadByte();
        var cards = reader.ReadUInt32();
        for (var word = 0; word < cards * 3; word++)
        {
            reader.ReadUInt32();
        }

        var head = recorded[..^reader.Remaining];
        Assert.Equal(PacketError.None, DataEnvelope.TryUnwrap(reader.ReadCountedBytes(), ushort.MaxValue, out var contents));
        Assert.Equal((PacketError.None, 0), (reader.Error, reader.Remaining));

        var body = new ArrayBufferWriter<byte>();
        body.Write(head);
        new PacketWriter(body).WriteCountedBytes(DataEnvelope.Wrap(WithRewards(contents)));
        return body.WrittenSpan.ToArray();
    }

    // The cards' details with each definition replaced by the one reward it holds.
    private static byte[] WithRewards(byte[] contents)
    {
        const int CellSize = 24;
        const int RewardSize = 35;

        var details = new ArrayBufferWriter<byte>();
        var reader = new PacketReader(contents);
        var count = reader.ReadUInt32();
        details.Write(contents.AsSpan(0, sizeof(uint)));
        for (var detail = 0; detail < count; detail++)
        {
            // The detail's id and the card's.
            Copy(ref reader, contents, details, 2 * sizeof(uint));

            Assert.Equal(DefinitionId, reader.ReadUInt32());
            reader.ReadUInt32();
            reader.ReadUtf16String();
            Skip(ref reader, 3);
            reader.ReadUtf16String();
            Skip(ref reader, 1);
            for (var items = reader.ReadUInt32(); items > 0; items--)
            {
                Skip(ref reader, (3 * sizeof(uint)) + sizeof(ushort));
                reader.ReadUtf16String();
            }

            Skip(ref reader, (int)reader.ReadUInt32() * 15);
            Assert.Equal(1u, reader.ReadUInt32());
            Copy(ref reader, contents, details, RewardSize);

            var cells = BinaryPrimitives.ReadUInt32LittleEndian(contents.AsSpan(contents.Length - reader.Remaining));
            Copy(ref reader, contents, details, sizeof(uint) + ((int)cells * CellSize));
        }

        Assert.Equal((PacketError.None, 0), (reader.Error, reader.Remaining));
        return details.WrittenSpan.ToArray();
    }

    private static void Copy(ref PacketReader reader, byte[] from, ArrayBufferWriter<byte> to, int length)
    {
        to.Write(from.AsSpan(from.Length - reader.Remaining, length));
        Skip(ref reader, length);
    }

    private static void Skip(ref PacketReader reader, int length)
    {
        for (var index = 0; index < length; index++)
        {
            reader.ReadByte();
        }
    }
}
