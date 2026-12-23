using System.Buffers;
using System.Buffers.Binary;
using OpenTaan.Protocol;

namespace OpenTaan.GameServer.DataSub;

/// <summary>
/// The client's shop table, every field of every record kept: the stocks the shop lists,
/// each with its rows, then every row by its id.
/// </summary>
/// <remarks>
/// <para>
/// The records are two maps, each a 32-bit count and then, for each entry, a 32-bit key and
/// the place of an object: the first files <see cref="StockDef"/>s by their ids, the second
/// <see cref="StockInst"/>s. A place holds an object written there or names one written
/// before it, as each row names the stock it is in. Reading the records and writing them
/// again gives the same bytes.
/// </para>
/// <para>
/// The client's shop lists the stocks of the first map and their rows, and finds the row a
/// buy names in the second map, which also holds rows no stock lists. The table is told from
/// others by its content: the first map's first entry must be a stock. One that holds no
/// stocks is read as one.
/// </para>
/// <para>
/// A table is refused when a place names an object no place before it holds, or one of the
/// other class; when two objects have one key; when two stocks, or two rows, have one id, as
/// the client's maps find each by its id; and when its objects nest more than
/// <see cref="MostNesting"/> deep. The client's tables do none of these.
/// </para>
/// </remarks>
public sealed class ShopTable
{
    /// <summary>The deepest a place may be: in a map, in a stock, in a row, and so on.</summary>
    public const int MostNesting = 8;

    /// <summary>The table, as a refusal names it.</summary>
    internal const string Name = "the client's shop table";

    private const int SmallestEntry = sizeof(uint) + RecordObject.SmallestPlace;

    private readonly Dictionary<ushort, object> _objects;

    /// <summary>A table of <paramref name="stocks"/> and <paramref name="rows"/>.</summary>
    /// <param name="stocks">The first map: the stocks the shop lists, in order.</param>
    /// <param name="rows">The second map: every row, in order.</param>
    /// <exception cref="ArgumentException">The table is one the remarks refuse.</exception>
    public ShopTable(IReadOnlyList<KeyedPlace<StockDef>> stocks, IReadOnlyList<KeyedPlace<StockInst>> rows)
    {
        ArgumentNullException.ThrowIfNull(stocks);
        ArgumentNullException.ThrowIfNull(rows);
        Stocks = stocks;
        Rows = rows;
        _objects = Index.Of(stocks, rows, out var problem) ?? throw new ArgumentException(problem, nameof(stocks));
    }

    private ShopTable(IReadOnlyList<KeyedPlace<StockDef>> stocks, IReadOnlyList<KeyedPlace<StockInst>> rows, Dictionary<ushort, object> objects)
    {
        Stocks = stocks;
        Rows = rows;
        _objects = objects;
    }

    /// <summary>The first map: the stocks the shop lists, in order.</summary>
    public IReadOnlyList<KeyedPlace<StockDef>> Stocks { get; }

    /// <summary>The second map: every row, in order.</summary>
    public IReadOnlyList<KeyedPlace<StockInst>> Rows { get; }

    /// <summary>The table a refusal leaves: it holds nothing.</summary>
    internal static ShopTable Empty { get; } = new([], [], []);

    /// <summary>Reads the table from its records, all of them: anything after the last one is refused.</summary>
    /// <param name="records">The records, as the client's own file holds them once taken out of it.</param>
    /// <param name="table">The table, or an empty one when the records are refused.</param>
    /// <returns>Why the records are refused, or null when they are not.</returns>
    public static string? TryRead(ReadOnlySpan<byte> records, out ShopTable table)
    {
        table = Empty;
        if (!Holds(records))
        {
            return ClientTables.NotHeld(Name, records);
        }

        var reader = new PacketReader(records);
        var walk = new RecordsReader();
        var stocks = reader.ReadList(SmallestEntry, walk.StockEntry);
        var rows = reader.ReadList(SmallestEntry, walk.RowEntry);
        var error = reader.Error != PacketError.None ? reader.Error
            : reader.Remaining != 0 ? PacketError.TrailingBytes
            : PacketError.None;
        var problem = walk.TooDeep ? $"its objects nest more than {MostNesting} deep"
            : error != PacketError.None ? RecordObject.Describe(error, records.Length - reader.Remaining)
            : TryCreate(stocks, rows, out table);
        return problem is null ? null : $"its records cannot be read as {Name}: {problem}";
    }

    /// <summary>
    /// Reads the rows the server sells from a file of the table in any
    /// <see cref="ClientDataFormat"/>: the client's own, its XML, or the JSON of those rows.
    /// </summary>
    /// <param name="file">The whole file.</param>
    /// <param name="rows">The rows, or none when the file is refused.</param>
    /// <returns>Why the file is refused, or null when it is not.</returns>
    /// <seealso cref="TryGetListedRows"/>
    public static string? TryReadRows(ReadOnlySpan<byte> file, out IReadOnlyList<ShopRow> rows)
    {
        rows = [];
        ShopTable table;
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
                if (ShopTableXml.TryRead(file, out table, out _) is { } xmlProblem)
                {
                    return xmlProblem;
                }

                break;
            case ClientDataFormat.Json:
                return ShopTableJson.TryRead(file, out rows);
            default:
                return ClientDataFile.InNoFormat;
        }

        return table.TryGetListedRows(out rows);
    }

    /// <summary>
    /// The rows the shop lists, as this server sells them: in order, each row of a stock of
    /// the first map that gives an item or sells a bingo card.
    /// </summary>
    /// <remarks>
    /// A row's items are its first and then its second, leaving out an item of id 0, and an
    /// item that lasts some days and has a quantity of 0 gives 1, as the client shows such an
    /// item by its days alone. A row that gives a second item and no first is refused: a buy
    /// request places the items by where they are in the row. A row's lowest level is its
    /// stock's, left out when it is the first, which every character has.
    /// </remarks>
    /// <param name="rows">The rows, or none when the table is refused.</param>
    /// <returns>Why the table is refused, or null when it is not.</returns>
    public string? TryGetListedRows(out IReadOnlyList<ShopRow> rows)
    {
        rows = [];
        var listed = new List<ShopRow>();
        foreach (var entry in Stocks)
        {
            var stock = Resolve(entry.Place);
            foreach (var place in stock.Rows)
            {
                var row = Resolve(place);
                if (row is { FirstItemId: 0, SecondItemId: not 0 })
                {
                    return $"row {row.Id} gives a second item and no first, which the client's rows never do";
                }

                if (row.BingoCardId != 0 || row.FirstItemId != 0)
                {
                    listed.Add(new ShopRow(
                        row.Id,
                        (ShopCurrency)row.Currency,
                        row.Price,
                        ItemsOf(row),
                        row.BingoCardId == 0 ? null : row.BingoCardId,
                        stock.MinimumLevel <= 1 ? null : stock.MinimumLevel,
                        row.GivenGold == 0 ? null : row.GivenGold));
                }
            }
        }

        rows = listed;
        return null;
    }

    /// <summary>The table's records, as the client's own file holds them.</summary>
    public byte[] ToRecords()
    {
        var destination = new ArrayBufferWriter<byte>();
        var writer = new PacketWriter(destination);
        writer.WriteList(Stocks, static (writer, entry) =>
        {
            writer.WriteUInt32(entry.Key);
            RecordObject.WritePlace(writer, entry.Place, static (writer, stock) => stock.Write(writer));
        });
        writer.WriteList(Rows, static (writer, entry) =>
        {
            writer.WriteUInt32(entry.Key);
            RecordObject.WritePlace(writer, entry.Place, static (writer, row) => row.Write(writer));
        });
        return destination.WrittenSpan.ToArray();
    }

    /// <summary>The object <paramref name="place"/> holds: the one written there, or the one written before it under its key.</summary>
    public T Resolve<T>(ObjectPlace<T> place)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(place);
        return place.Written ?? (T)_objects[place.ObjectKey];
    }

    /// <summary>A table of <paramref name="stocks"/> and <paramref name="rows"/>, or why there is none.</summary>
    internal static string? TryCreate(IReadOnlyList<KeyedPlace<StockDef>> stocks, IReadOnlyList<KeyedPlace<StockInst>> rows, out ShopTable table)
    {
        var objects = Index.Of(stocks, rows, out var problem);
        table = objects is null ? Empty : new ShopTable(stocks, rows, objects);
        return problem;
    }

    // The count, then either no stocks or a first one after its key.
    internal static bool Holds(ReadOnlySpan<byte> records)
    {
        const int FirstHeader = sizeof(uint) + sizeof(uint);
        return (records.Length >= sizeof(uint) && BinaryPrimitives.ReadUInt32LittleEndian(records) == 0)
            || (records.Length >= FirstHeader && RecordObject.Starts<StockDef>(records[FirstHeader..]));
    }

    private static ShopRowItem[] ItemsOf(StockInst row)
    {
        return row.FirstItemId == 0 ? []
            : row.SecondItemId == 0 ? [ItemOf(row.FirstItemId, row.FirstQuantity, row.FirstDays)]
            : [ItemOf(row.FirstItemId, row.FirstQuantity, row.FirstDays), ItemOf(row.SecondItemId, row.SecondQuantity, row.SecondDays)];

        static ShopRowItem ItemOf(uint itemId, ushort quantity, ushort days) =>
            new(itemId, quantity == 0 && days != 0 ? (ushort)1 : quantity, days == 0 ? null : days);
    }

    // Reads the records' places, counting how deep they nest so that a file cannot nest them
    // deeper than the stack would hold.
    private sealed class RecordsReader
    {
        private static readonly ObjectPlace<StockDef> NoStock = new(0, null);
        private static readonly ObjectPlace<StockInst> NoRow = new(0, null);

        private int _depth;

        public bool TooDeep { get; private set; }

        public KeyedPlace<StockDef> StockEntry(ref PacketReader reader) => new(reader.ReadUInt32(), Stock(ref reader));

        public KeyedPlace<StockInst> RowEntry(ref PacketReader reader) => new(reader.ReadUInt32(), Row(ref reader));

        private ObjectPlace<StockDef> Stock(ref PacketReader reader)
        {
            if (!Enter(ref reader))
            {
                return NoStock;
            }

            var place = RecordObject.ReadPlace(ref reader, (ref PacketReader fields) => StockDef.Read(ref fields, Row));
            _depth--;
            return place;
        }

        private ObjectPlace<StockInst> Row(ref PacketReader reader)
        {
            if (!Enter(ref reader))
            {
                return NoRow;
            }

            var place = RecordObject.ReadPlace(ref reader, (ref PacketReader fields) => StockInst.Read(ref fields, Stock));
            _depth--;
            return place;
        }

        private bool Enter(ref PacketReader reader)
        {
            if (_depth == MostNesting)
            {
                TooDeep = true;
                reader.Fail(PacketError.Unsupported);
                return false;
            }

            _depth++;
            return true;
        }
    }

    // Files every object under its key in the order the records hold them, each before its
    // fields as the client does, and refuses the tables the remarks refuse.
    private sealed class Index
    {
        private readonly Dictionary<ushort, object> _objects = [];
        private readonly HashSet<uint> _stockIds = [];
        private readonly HashSet<uint> _rowIds = [];

        public static Dictionary<ushort, object>? Of(IReadOnlyList<KeyedPlace<StockDef>> stocks, IReadOnlyList<KeyedPlace<StockInst>> rows, out string? problem)
        {
            var index = new Index();
            problem = stocks.Select(entry => index.Visit(entry.Place, depth: 1)).FirstOrDefault(found => found is not null)
                ?? rows.Select(entry => index.Visit(entry.Place, depth: 1)).FirstOrDefault(found => found is not null);
            return problem is null ? index._objects : null;
        }

        private string? Visit(ObjectPlace<StockDef> place, int depth)
        {
            if (Enter(place, depth, "stock") is { } problem)
            {
                return problem;
            }

            if (place.Written is not { } stock)
            {
                return null;
            }

            return !_stockIds.Add(stock.Id) ? $"two stocks have the id {stock.Id}"
                : stock.Rows.Select(row => Visit(row, depth + 1)).FirstOrDefault(found => found is not null);
        }

        private string? Visit(ObjectPlace<StockInst> place, int depth)
        {
            if (Enter(place, depth, "row") is { } problem)
            {
                return problem;
            }

            if (place.Written is not { } row)
            {
                return null;
            }

            return !_rowIds.Add(row.Id) ? $"two rows have the id {row.Id}" : Visit(row.Stock, depth + 1);
        }

        private string? Enter<T>(ObjectPlace<T> place, int depth, string kind)
            where T : class
        {
            ArgumentNullException.ThrowIfNull(place);
            if (depth > MostNesting)
            {
                return $"its objects nest more than {MostNesting} deep";
            }

            if (place.Written is { } written)
            {
                return _objects.TryAdd(place.ObjectKey, written) ? null : $"two objects have the key {place.ObjectKey}";
            }

            return !_objects.TryGetValue(place.ObjectKey, out var before) ? $"a place for a {kind} names the key {place.ObjectKey}, which no object before it has"
                : before is not T ? $"a place for a {kind} names the key {place.ObjectKey}, which an object of another class has"
                : null;
        }
    }
}
