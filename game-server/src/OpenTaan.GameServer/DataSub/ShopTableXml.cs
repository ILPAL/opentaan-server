using System.Xml.Linq;
using OpenTaan.Protocol.Data;
using static OpenTaan.GameServer.DataSub.ClientDataXml;

namespace OpenTaan.GameServer.DataSub;

/// <summary>
/// The XML of the client's shop table: every field of every record, and how the client's
/// own file wraps them, so that it converts back to that file.
/// </summary>
/// <remarks>
/// <para>
/// The root, <c>ShopTable</c>, says how the client's own file wraps the records, as
/// <see cref="ClientDataXml"/> has it. In it, <c>Stocks</c> holds the first map and then
/// <c>Rows</c> the second, each entry in order. A <c>Stock</c> holds its rows, and a
/// <c>Row</c> in it is a row of that stock. A row anywhere else names its stock by its id in
/// <c>stock</c>, or holds the stock where the records write it for the first time. A place
/// that names an object written before it is a <c>StockRef</c> or a <c>RowRef</c>, naming
/// the object by its <c>id</c>.
/// </para>
/// <para>
/// An entry's <c>key</c> is written only where it differs from its object's <c>id</c>, and
/// an object's <c>objectKey</c> only where it differs from its place among the objects
/// written, in the order the records hold them, from 0; when not there, they are read as
/// those. Reading also refuses a reference to an object no element before it holds, and
/// two stocks, or two rows, with one id.
/// </para>
/// </remarks>
public static class ShopTableXml
{
    private const string StockElement = "Stock";
    private const string RowElement = "Row";
    private const string StockRefElement = "StockRef";
    private const string RowRefElement = "RowRef";

    private const string Explanation =
        " The client's shop table, every field of every record, so that it converts back to the client's own file."
        + " Stocks are what the shop lists, each with its rows; Rows are every row, by its id."
        + " A field named by an offset is one whose meaning is not known."
        + " A key is written only where it differs from its object's id, and an objectKey only where it differs"
        + " from the object's place among those written, from 0. ";

    private static readonly string KeyName = Name(nameof(KeyedPlace<StockDef>.Key));
    private static readonly string ObjectKeyName = Name(nameof(ObjectPlace<StockDef>.ObjectKey));
    private static readonly string IdName = Name(nameof(StockDef.Id));
    private static readonly string StockName = Name(nameof(StockInst.Stock));

    /// <summary>The XML of <paramref name="table"/>, whose own file wraps its records as <paramref name="wrapping"/> says.</summary>
    /// <exception cref="ArgumentException">A text holds a character XML cannot.</exception>
    public static byte[] Write(ShopTable table, EnvelopeWrapping wrapping)
    {
        ArgumentNullException.ThrowIfNull(table);
        var writer = new Writer(table);
        var stocks = new XElement(nameof(ShopTable.Stocks), table.Stocks.Select(writer.StockEntry).ToList());
        var rows = new XElement(nameof(ShopTable.Rows), table.Rows.Select(writer.RowEntry).ToList());
        return ClientDataXml.Write(Explanation, Root(nameof(ShopTable), wrapping, stocks, rows));
    }

    /// <summary>Reads the table, and how its own file wraps its records.</summary>
    /// <param name="xml">The whole file.</param>
    /// <param name="table">The table, or an empty one when the file is refused.</param>
    /// <param name="wrapping">How the client's own file wraps the records.</param>
    /// <returns>Why the file is refused, or null when it is not.</returns>
    public static string? TryRead(ReadOnlySpan<byte> xml, out ShopTable table, out EnvelopeWrapping wrapping)
    {
        var read = ShopTable.Empty;
        var problem = ClientDataXml.TryRead(xml, nameof(ShopTable), root =>
        {
            var sections = Sections(root, nameof(ShopTable.Stocks), nameof(ShopTable.Rows));
            var reader = new Reader();
            var stocks = Children(sections[0], StockElement, StockRefElement).Select(reader.StockEntry).ToList();
            var rows = Children(sections[1], RowElement, RowRefElement).Select(reader.RowEntry).ToList();
            if (ShopTable.TryCreate(stocks, rows, out read) is { } invalid)
            {
                throw Refusal(root, invalid);
            }
        }, out wrapping);
        table = read;
        return problem;
    }

    private static XAttribute Field(string member, object value) => new(Name(member), value);

    // Writes the places in the order the records hold them, counting the objects written.
    private sealed class Writer(ShopTable table)
    {
        private int _written;

        public XElement StockEntry(KeyedPlace<StockDef> entry) => Stock(entry.Place, entry.Key);

        public XElement RowEntry(KeyedPlace<StockInst> entry) => Row(entry.Place, holder: null, entry.Key);

        private XElement Stock(ObjectPlace<StockDef> place, uint? key)
        {
            var stock = table.Resolve(place);
            if (place.Written is null)
            {
                return new XElement(StockRefElement, KeyOf(key, stock.Id), new XAttribute(IdName, stock.Id));
            }

            var element = new XElement(
                StockElement,
                KeyOf(key, stock.Id),
                ObjectKeyOf(place),
                new XAttribute(IdName, stock.Id),
                Field(nameof(StockDef.Field18), stock.Field18),
                Field(nameof(StockDef.Field1C), stock.Field1C),
                Field(nameof(StockDef.Field20), stock.Field20),
                Field(nameof(StockDef.Field24), stock.Field24),
                Field(nameof(StockDef.MinimumLevel), stock.MinimumLevel),
                Field(nameof(StockDef.Field2A), stock.Field2A));
            element.Add(stock.Rows.Select(row => Row(row, place.ObjectKey, key: null)).ToList());
            return element;
        }

        private XElement Row(ObjectPlace<StockInst> place, ushort? holder, uint? key)
        {
            var row = table.Resolve(place);
            if (place.Written is null)
            {
                return new XElement(RowRefElement, KeyOf(key, row.Id), new XAttribute(IdName, row.Id));
            }

            var element = new XElement(RowElement, KeyOf(key, row.Id), ObjectKeyOf(place), new XAttribute(IdName, row.Id));
            if (row.Stock.Written is null && row.Stock.ObjectKey != holder)
            {
                element.Add(new XAttribute(StockName, table.Resolve(row.Stock).Id));
            }

            element.Add(
                Field(nameof(StockInst.FirstItemId), row.FirstItemId),
                Field(nameof(StockInst.FirstQuantity), row.FirstQuantity),
                Field(nameof(StockInst.FirstDays), row.FirstDays),
                Field(nameof(StockInst.SecondItemId), row.SecondItemId),
                Field(nameof(StockInst.SecondQuantity), row.SecondQuantity),
                Field(nameof(StockInst.SecondDays), row.SecondDays),
                Field(nameof(StockInst.BingoCardId), row.BingoCardId),
                Field(nameof(StockInst.GivenGold), row.GivenGold),
                Field(nameof(StockInst.Currency), row.Currency),
                Field(nameof(StockInst.Price), row.Price),
                Field(nameof(StockInst.Field30), row.Field30),
                Field(nameof(StockInst.Field34), row.Field34),
                Field(nameof(StockInst.Field38), row.Field38));
            if (row.Stock.Written is not null)
            {
                element.Add(Stock(row.Stock, key: null));
            }

            return element;
        }

        private static XAttribute? KeyOf(uint? key, uint id) =>
            key is { } value && value != id ? new XAttribute(KeyName, value) : null;

        private XAttribute? ObjectKeyOf<T>(ObjectPlace<T> place)
            where T : class
        {
            var written = _written++;
            return place.ObjectKey != written ? new XAttribute(ObjectKeyName, place.ObjectKey) : null;
        }
    }

    // Reads the places in the order the records hold them, counting the objects written and
    // filing each stock's and row's key by its id for the places that name it later.
    private sealed class Reader
    {
        private readonly Dictionary<uint, ushort> _stocks = [];
        private readonly Dictionary<uint, ushort> _rows = [];
        private int _written;

        public KeyedPlace<StockDef> StockEntry(XElement element)
        {
            var place = Stock(element, depth: 1, keyed: true, out var key);
            return new KeyedPlace<StockDef>(key, place);
        }

        public KeyedPlace<StockInst> RowEntry(XElement element)
        {
            var place = Row(element, depth: 1, holder: null, keyed: true, out var key);
            return new KeyedPlace<StockInst>(key, place);
        }

        private ObjectPlace<StockDef> Stock(XElement element, int depth, bool keyed, out uint key)
        {
            var fields = Open(element, depth, keyed, out var id, out key);
            if (element.Name == StockRefElement)
            {
                return new ObjectPlace<StockDef>(Earlier(element, _stocks, id, StockElement), Written: null);
            }

            var objectKey = Filed(element, fields, _stocks, id);
            var rows = Children(element, RowElement, RowRefElement)
                .Select(row => Row(row, depth + 1, holder: objectKey, keyed: false, out _))
                .ToList();
            var stock = new StockDef(
                Id: id,
                Field18: fields.Number<ushort>(Name(nameof(StockDef.Field18))),
                Field1C: fields.Text(Name(nameof(StockDef.Field1C))),
                Field20: fields.Text(Name(nameof(StockDef.Field20))),
                Field24: fields.Text(Name(nameof(StockDef.Field24))),
                MinimumLevel: fields.Number<ushort>(Name(nameof(StockDef.MinimumLevel))),
                Field2A: fields.Number<byte>(Name(nameof(StockDef.Field2A))),
                Rows: rows);
            fields.NoOthers();
            return new ObjectPlace<StockDef>(objectKey, stock);
        }

        private ObjectPlace<StockInst> Row(XElement element, int depth, ushort? holder, bool keyed, out uint key)
        {
            var fields = Open(element, depth, keyed, out var id, out key);
            if (element.Name == RowRefElement)
            {
                return new ObjectPlace<StockInst>(Earlier(element, _rows, id, RowElement), Written: null);
            }

            var objectKey = Filed(element, fields, _rows, id);
            var named = fields.OptionalNumber<uint>(StockName);
            ObjectPlace<StockDef> stock = (named, Children(element, StockElement)) switch
            {
                ({ } stockId, []) => new(Earlier(element, _stocks, stockId, StockElement), Written: null),
                (null, [var written]) => Stock(written, depth + 1, keyed: false, out _),
                (null, []) => holder is { } stockKey ? new(stockKey, Written: null)
                    : throw Refusal(element, $"{RowElement} is in no {StockElement}, so it names its {StockName} or holds its {StockElement}"),
                _ => throw Refusal(element, $"{RowElement} names its {StockName} or holds one {StockElement}, not both nor more"),
            };
            var row = new StockInst(
                Id: id,
                Stock: stock,
                FirstItemId: fields.Number<uint>(Name(nameof(StockInst.FirstItemId))),
                FirstQuantity: fields.Number<ushort>(Name(nameof(StockInst.FirstQuantity))),
                FirstDays: fields.Number<ushort>(Name(nameof(StockInst.FirstDays))),
                SecondItemId: fields.Number<uint>(Name(nameof(StockInst.SecondItemId))),
                SecondQuantity: fields.Number<ushort>(Name(nameof(StockInst.SecondQuantity))),
                SecondDays: fields.Number<ushort>(Name(nameof(StockInst.SecondDays))),
                BingoCardId: fields.Number<uint>(Name(nameof(StockInst.BingoCardId))),
                GivenGold: fields.Number<uint>(Name(nameof(StockInst.GivenGold))),
                Currency: fields.Number<byte>(Name(nameof(StockInst.Currency))),
                Price: fields.Number<uint>(Name(nameof(StockInst.Price))),
                Field30: fields.Number<byte>(Name(nameof(StockInst.Field30))),
                Field34: fields.Text(Name(nameof(StockInst.Field34))),
                Field38: fields.Number<byte>(Name(nameof(StockInst.Field38))));
            fields.NoOthers();
            return new ObjectPlace<StockInst>(objectKey, row);
        }

        // The element's fields, its id, and its key when it is an entry of a map. A reference
        // has no other field and holds nothing.
        private static Fields Open(XElement element, int depth, bool keyed, out uint id, out uint key)
        {
            if (depth > ShopTable.MostNesting)
            {
                throw Refusal(element, $"its objects nest more than {ShopTable.MostNesting} deep");
            }

            var fields = new Fields(element);
            id = fields.Number<uint>(IdName);
            key = keyed ? fields.OptionalNumber<uint>(KeyName) ?? id : 0;
            if (element.Name == StockRefElement || element.Name == RowRefElement)
            {
                fields.NoOthers();
                if (Children(element) is [var held, ..])
                {
                    throw Refusal(held, $"{element.Name} holds {held.Name}, where it holds nothing");
                }
            }

            return fields;
        }

        // The key of the object written before with `id`.
        private static ushort Earlier(XElement element, Dictionary<uint, ushort> filed, uint id, string kind) =>
            filed.TryGetValue(id, out var objectKey) ? objectKey
            : throw Refusal(element, $"{element.Name} names the {kind} {id}, which no {kind} before it is");

        // The key of an object written here, filed by its id.
        private ushort Filed(XElement element, Fields fields, Dictionary<uint, ushort> filed, uint id)
        {
            var written = _written++;
            var objectKey = fields.OptionalNumber<ushort>(ObjectKeyName)
                ?? (written <= ushort.MaxValue ? (ushort)written
                    : throw Refusal(element, $"an object after the first {ushort.MaxValue + 1} needs its {ObjectKeyName}"));
            return filed.TryAdd(id, objectKey) ? objectKey
                : throw Refusal(element, $"a {element.Name} before this one has the id {id}");
        }
    }
}
