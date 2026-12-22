using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using OpenTaan.Protocol.Data;

namespace OpenTaan.GameServer.DataSub;

/// <summary>
/// The XML of the client's item drop table: every field of every record, and how the
/// client's own file wraps them, so that it converts back to that file.
/// </summary>
/// <remarks>
/// <para>
/// The root, <c>ItemDropTable</c>, says how the client's own file wraps the records: whether
/// they are <c>compressed</c>, and the <c>scrambleKey</c>. In it, <c>Items</c> holds an
/// <c>Item</c> for each definition and then <c>Drops</c> a <c>Drop</c> for each row, in
/// order, every field an attribute named as the record's member is, in camel case. An item's
/// <c>key</c> and <c>objectKey</c> are written only where they differ from what the client's
/// table gives them, its <c>itemId</c> and its place among the items, and are read as those
/// when they are not there.
/// </para>
/// <para>
/// A number is decimal, or hexadecimal after <c>0x</c>. A line break or a tab in a text is
/// written as a character reference, which XML keeps as it is.
/// </para>
/// <para>
/// Reading refuses whatever it does not expect: another element or attribute, text between
/// elements, a missing field, a number its field cannot hold, and a document type, so that
/// no entity is ever expanded.
/// </para>
/// </remarks>
public static class ItemDropTableXml
{
    private const string ItemElement = "Item";
    private const string DropElement = "Drop";

    private const string Explanation =
        " The client's item drop table, every field of every record, so that it converts back to the client's own file."
        + " A field named by an offset is one whose meaning is not known."
        + " An item's key and objectKey are written only where they differ from its itemId and its place among the items. ";

    private static readonly XmlWriterSettings WriterSettings = new()
    {
        Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        Indent = true,
        IndentChars = "  ",
        NewLineChars = "\n",
        NewLineHandling = NewLineHandling.Replace,
    };

    private static readonly XmlReaderSettings ReaderSettings = new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        MaxCharactersInDocument = ClientDataFile.MaximumSize,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true,
        IgnoreWhitespace = true,
    };

    private static readonly string CompressedName = Name(nameof(EnvelopeWrapping.Compressed));
    private static readonly string ScrambleKeyName = Name(nameof(EnvelopeWrapping.ScrambleKey));

    /// <summary>The XML of <paramref name="table"/>, whose own file wraps its records as <paramref name="wrapping"/> says.</summary>
    /// <exception cref="ArgumentException">A text holds a character XML cannot.</exception>
    public static byte[] Write(ItemDropTable table, EnvelopeWrapping wrapping)
    {
        ArgumentNullException.ThrowIfNull(table);

        var root = new XElement(
            nameof(ItemDropTable),
            new XAttribute(CompressedName, wrapping.Compressed),
            new XAttribute(ScrambleKeyName, $"0x{wrapping.ScrambleKey:X8}"),
            new XElement(nameof(ItemDropTable.Items), table.Items.Select(ElementOf)),
            new XElement(nameof(ItemDropTable.Drops), table.Drops.Select(ElementOf)));

        using var stream = new MemoryStream();
        using (var writer = XmlWriter.Create(stream, WriterSettings))
        {
            new XDocument(new XComment(Explanation), root).Save(writer);
        }

        return stream.ToArray();
    }

    /// <summary>Reads the table, and how its own file wraps its records.</summary>
    /// <param name="xml">The whole file.</param>
    /// <param name="table">The table, or an empty one when the file is refused.</param>
    /// <param name="wrapping">How the client's own file wraps the records.</param>
    /// <returns>Why the file is refused, or null when it is not.</returns>
    public static string? TryRead(ReadOnlySpan<byte> xml, out ItemDropTable table, out EnvelopeWrapping wrapping)
    {
        table = new ItemDropTable([], []);
        wrapping = default;
        try
        {
            var root = Load(xml).Root!;
            if (root.Name != nameof(ItemDropTable))
            {
                throw Refusal(root, $"the root is {root.Name}, not {nameof(ItemDropTable)}");
            }

            var fields = new Fields(root);
            var compressed = fields.Boolean(CompressedName);
            var scrambleKey = fields.Number<uint>(ScrambleKeyName);
            fields.NoOthers();

            var sections = Children(root, name: null);
            if (sections is not [{ } items, { } drops]
                || items.Name != nameof(ItemDropTable.Items)
                || drops.Name != nameof(ItemDropTable.Drops))
            {
                throw Refusal(root, $"{nameof(ItemDropTable)} holds {nameof(ItemDropTable.Items)} and then {nameof(ItemDropTable.Drops)}, and nothing else");
            }

            NoAttributes(items);
            NoAttributes(drops);
            table = new ItemDropTable(
                [.. Children(items, ItemElement).Select(ItemOf)],
                [.. Children(drops, DropElement).Select(DropOf)]);
            wrapping = new EnvelopeWrapping(compressed, scrambleKey);
            return null;
        }
        catch (XmlException exception)
        {
            return $"it is not well-formed XML: {exception.Message}";
        }
        catch (InvalidDataException exception)
        {
            return exception.Message;
        }
    }

    private static XDocument Load(ReadOnlySpan<byte> xml)
    {
        using var stream = new MemoryStream(xml.ToArray(), writable: false);
        using var reader = XmlReader.Create(stream, ReaderSettings);
        return XDocument.Load(reader, LoadOptions.SetLineInfo);
    }

    private static XElement ElementOf(GameItemDef item, int place)
    {
        var element = new XElement(ItemElement);
        if (item.Key != item.ItemId)
        {
            element.Add(new XAttribute(Name(nameof(GameItemDef.Key)), item.Key));
        }

        if (item.ObjectKey != place)
        {
            element.Add(new XAttribute(Name(nameof(GameItemDef.ObjectKey)), item.ObjectKey));
        }

        element.Add(
            new XAttribute(Name(nameof(GameItemDef.ItemId)), item.ItemId),
            new XAttribute(Name(nameof(GameItemDef.Field0A)), item.Field0A),
            new XAttribute(Name(nameof(GameItemDef.Field0C)), item.Field0C),
            new XAttribute(Name(nameof(GameItemDef.Field10)), item.Field10),
            new XAttribute(Name(nameof(GameItemDef.Field14)), item.Field14),
            new XAttribute(Name(nameof(GameItemDef.Field18)), item.Field18),
            new XAttribute(Name(nameof(GameItemDef.Field1C)), item.Field1C));
        return element;
    }

    private static XElement ElementOf(ItemDropRow row) => new(
        DropElement,
        new XAttribute(Name(nameof(ItemDropRow.ItemId)), row.ItemId),
        new XAttribute(Name(nameof(ItemDropRow.MinQuality)), row.MinQuality),
        new XAttribute(Name(nameof(ItemDropRow.MaxQuality)), row.MaxQuality),
        new XAttribute(Name(nameof(ItemDropRow.WeightAtMin)), row.WeightAtMin),
        new XAttribute(Name(nameof(ItemDropRow.WeightAtMax)), row.WeightAtMax));

    private static GameItemDef ItemOf(XElement element, int place)
    {
        var fields = new Fields(element);
        var itemId = fields.Number<ushort>(Name(nameof(GameItemDef.ItemId)));
        var item = new GameItemDef(
            Key: fields.OptionalNumber<ushort>(Name(nameof(GameItemDef.Key))) ?? itemId,
            ObjectKey: fields.OptionalNumber<ushort>(Name(nameof(GameItemDef.ObjectKey)))
                ?? (place <= ushort.MaxValue ? (ushort)place : throw Refusal(element, $"an item after the first {ushort.MaxValue + 1} needs its {Name(nameof(GameItemDef.ObjectKey))}")),
            ItemId: itemId,
            Field0A: fields.Number<ushort>(Name(nameof(GameItemDef.Field0A))),
            Field0C: fields.Number<ushort>(Name(nameof(GameItemDef.Field0C))),
            Field10: fields.Number<uint>(Name(nameof(GameItemDef.Field10))),
            Field14: fields.Text(Name(nameof(GameItemDef.Field14))),
            Field18: fields.Number<uint>(Name(nameof(GameItemDef.Field18))),
            Field1C: fields.Number<uint>(Name(nameof(GameItemDef.Field1C))));
        fields.NoOthers();
        return item;
    }

    private static ItemDropRow DropOf(XElement element)
    {
        var fields = new Fields(element);
        var row = new ItemDropRow(
            ItemId: fields.Number<ushort>(Name(nameof(ItemDropRow.ItemId))),
            MinQuality: fields.Number<int>(Name(nameof(ItemDropRow.MinQuality))),
            MaxQuality: fields.Number<int>(Name(nameof(ItemDropRow.MaxQuality))),
            WeightAtMin: fields.Number<int>(Name(nameof(ItemDropRow.WeightAtMin))),
            WeightAtMax: fields.Number<int>(Name(nameof(ItemDropRow.WeightAtMax))));
        fields.NoOthers();
        return row;
    }

    // The elements in `parent`, every one named `name` unless it is null; text is refused.
    private static List<XElement> Children(XElement parent, string? name)
    {
        var children = new List<XElement>();
        foreach (var node in parent.Nodes())
        {
            if (node is not XElement child)
            {
                throw Refusal(parent, $"{parent.Name} holds text, where it holds only elements");
            }

            if (name is not null && child.Name != name)
            {
                throw Refusal(child, $"{parent.Name} holds {child.Name}, where it holds only {name}");
            }

            children.Add(child);
        }

        return children;
    }

    private static void NoAttributes(XElement element) => new Fields(element).NoOthers();

    // The member's name as an attribute: in camel case, as the JSON names it.
    private static string Name(string member) => JsonNamingPolicy.CamelCase.ConvertName(member);

    private static InvalidDataException Refusal(XElement element, string problem) =>
        new($"line {((IXmlLineInfo)element).LineNumber}: {problem}");

    // Reads an element's attributes, each one once, and refuses any it was not asked for.
    private sealed class Fields(XElement element)
    {
        private readonly HashSet<string> _taken = [];

        public string? OptionalText(string name)
        {
            _taken.Add(name);
            return element.Attribute(name)?.Value;
        }

        public string Text(string name) =>
            OptionalText(name) ?? throw Refusal(element, $"{element.Name} has no {name}");

        public T Number<T>(string name)
            where T : struct, IBinaryInteger<T> =>
            Parse<T>(name, Text(name));

        public T? OptionalNumber<T>(string name)
            where T : struct, IBinaryInteger<T> =>
            OptionalText(name) is { } text ? Parse<T>(name, text) : null;

        public bool Boolean(string name) => Text(name) switch
        {
            "true" => true,
            "false" => false,
            var other => throw Refusal(element, $"{element.Name}'s {name} is {other}, not true or false"),
        };

        public void NoOthers()
        {
            if (element.Attributes().FirstOrDefault(attribute => !_taken.Contains(attribute.Name.ToString())) is { } extra)
            {
                throw Refusal(element, $"{element.Name} has {extra.Name}, which it does not take");
            }
        }

        private T Parse<T>(string name, string text)
            where T : struct, IBinaryInteger<T>
        {
            var parsed = text.StartsWith("0x", StringComparison.Ordinal)
                ? T.TryParse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value)
                : T.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
            return parsed ? value : throw Refusal(element, $"{element.Name}'s {name} is {text}, which is no number its field holds");
        }
    }
}
