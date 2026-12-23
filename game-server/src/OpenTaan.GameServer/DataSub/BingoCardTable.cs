using System.Buffers;
using System.Buffers.Binary;
using OpenTaan.Protocol;
using OpenTaan.Protocol.Bingo;

namespace OpenTaan.GameServer.DataSub;

/// <summary>
/// The client's bingo card table, every field of every record kept: each card, with the
/// materials it lists, its cells and its rewards.
/// </summary>
/// <remarks>
/// <para>
/// The records: a 32-bit count of cards, each a 32-bit key and then a
/// <see cref="BingoCardDef"/> object, which holds the objects of its parts. Reading them and
/// writing them again gives the same bytes.
/// </para>
/// <para>
/// The table is told from others by its content: the first card must be an object of the
/// client's bingo card class. One that holds no cards is read as one.
/// </para>
/// </remarks>
/// <param name="cards">The cards, in order.</param>
public sealed class BingoCardTable(IReadOnlyList<BingoCardDef> cards)
{
    /// <summary>The table, as a refusal names it.</summary>
    internal const string Name = "the client's bingo card table";

    /// <summary>The cards, in order.</summary>
    public IReadOnlyList<BingoCardDef> Cards { get; } = cards ?? throw new ArgumentNullException(nameof(cards));

    /// <summary>Reads the table from its records, all of them: anything after the last one is refused.</summary>
    /// <param name="records">The records, as the client's own file holds them once taken out of it.</param>
    /// <param name="table">The table, or an empty one when the records are refused.</param>
    /// <returns>Why the records are refused, or null when they are not.</returns>
    public static string? TryRead(ReadOnlySpan<byte> records, out BingoCardTable table)
    {
        table = new BingoCardTable([]);
        if (!Holds(records))
        {
            return ClientTables.NotHeld(Name, records);
        }

        var reader = new PacketReader(records);
        var cards = reader.ReadList(BingoCardDef.MinimumSize, BingoCardDef.Read);
        var error = reader.Error != PacketError.None ? reader.Error
            : reader.Remaining != 0 ? PacketError.TrailingBytes
            : PacketError.None;
        if (error != PacketError.None)
        {
            return $"its records cannot be read as {Name}: {RecordObject.Describe(error, records.Length - reader.Remaining)}";
        }

        table = new BingoCardTable(cards);
        return null;
    }

    /// <summary>
    /// Reads what the server uses of the cards from a file of the table in any
    /// <see cref="ClientDataFormat"/>: the client's own, its XML, or the JSON of just that.
    /// </summary>
    /// <param name="file">The whole file.</param>
    /// <param name="cards">The cards, or none when the file is refused.</param>
    /// <returns>Why the file is refused, or null when it is not.</returns>
    /// <seealso cref="TryGetDefinitions"/>
    public static string? TryReadDefinitions(ReadOnlySpan<byte> file, out IReadOnlyList<BingoCardDefinition> cards)
    {
        cards = [];
        BingoCardTable table;
        switch (ClientDataFile.FormatOf(file))
        {
            case ClientDataFormat.Original:
                var problem = OriginalFile.TryRead(file, out var records, out _);
                if (problem is not null || (problem = TryRead(records, out table)) is not null)
                {
                    return problem;
                }

                break;
            case ClientDataFormat.Xml:
                if (BingoCardTableXml.TryRead(file, out table, out _) is { } xmlProblem)
                {
                    return xmlProblem;
                }

                break;
            case ClientDataFormat.Json:
                return BingoCardTableJson.TryRead(file, out cards);
            default:
                return ClientDataFile.InNoFormat;
        }

        return table.TryGetDefinitions(out cards);
    }

    /// <summary>The cards as this server uses them, in order, each under the key the client finds it by.</summary>
    /// <remarks>
    /// A reward whose time to expire is on the last day the client can count has none: that
    /// is how the client's table writes one that never expires.
    /// </remarks>
    /// <param name="cards">The cards, or none when the table is refused.</param>
    /// <returns>Why the table is refused, or null when it is not.</returns>
    public string? TryGetDefinitions(out IReadOnlyList<BingoCardDefinition> cards)
    {
        cards = [];
        var definitions = new List<BingoCardDefinition>(Cards.Count);
        foreach (var card in Cards)
        {
            var rewards = new List<BingoRewardDefinition>(card.Rewards.Count);
            foreach (var reward in card.Rewards)
            {
                if (!TryReadExpiry(reward.Expires, out var expires))
                {
                    return $"a reward of card {card.Key} expires at a time past the end of its day";
                }

                rewards.Add(new BingoRewardDefinition(
                    (BingoRewardKind)reward.Kind,
                    reward.ItemIdOrAmount,
                    reward.Weight,
                    reward.Quantity,
                    reward.Variant1,
                    reward.Variant2,
                    reward.Variant3,
                    reward.Days == 0 ? null : reward.Days,
                    expires));
            }

            definitions.Add(new BingoCardDefinition(
                card.Key,
                card.GridSize,
                card.RequiredLines,
                [.. card.Cells.Select(cell => new BingoCellDefinition(cell.Position, (BingoCellKind)cell.Kind, cell.ObjectiveId, cell.MaterialItemId, cell.Required))],
                rewards));
        }

        cards = definitions;
        return null;
    }

    /// <summary>The table's records, as the client's own file holds them.</summary>
    public byte[] ToRecords()
    {
        var destination = new ArrayBufferWriter<byte>();
        new PacketWriter(destination).WriteList(Cards, static (writer, card) => card.Write(writer));
        return destination.WrittenSpan.ToArray();
    }

    // The count, then either no cards or a first one after its key.
    internal static bool Holds(ReadOnlySpan<byte> records)
    {
        const int FirstHeader = sizeof(uint) + sizeof(uint);
        return (records.Length >= sizeof(uint) && BinaryPrimitives.ReadUInt32LittleEndian(records) == 0)
            || (records.Length >= FirstHeader && RecordObject.Starts<BingoCardDef>(records[FirstHeader..]));
    }

    // The time a packed one shows, or null on the last day it can count, whatever the time
    // of day; false when the time of day is past the end of its day.
    private static bool TryReadExpiry(uint packed, out DateTime? expires)
    {
        expires = null;
        if ((ushort)packed == ushort.MaxValue)
        {
            return true;
        }

        try
        {
            expires = new GameDateTime(packed).ToDateTime();
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }
}
