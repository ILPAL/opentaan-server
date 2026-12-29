using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using OpenTaan.Protocol.Data;

namespace OpenTaan.GameServer.DataSub;

/// <summary>
/// What the XML of every table of the client's has in common: how it is written and read,
/// how its root says the client's own file wraps the records, and how a field is an
/// attribute.
/// </summary>
/// <remarks>
/// <para>
/// The root says whether the records are <c>compressed</c>, and the <c>scrambleKey</c>.
/// Every field is an attribute named as the record's member is, in camel case. A number is
/// decimal, or hexadecimal after <c>0x</c>, which for one with a fraction are its bits. A
/// line break or a tab in a text is written as a character reference, which XML keeps as it
/// is.
/// </para>
/// <para>
/// Reading refuses whatever it does not expect: another element or attribute, text between
/// elements, a missing field, a number its field cannot hold, and a document type, so that
/// no entity is ever expanded. A refusal names the line it is on.
/// </para>
/// </remarks>
internal static class ClientDataXml
{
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

    /// <summary>The root of a table's XML: its name, how the records are wrapped, and what it holds.</summary>
    public static XElement Root(string name, EnvelopeWrapping wrapping, params object[] content) => new(
        name,
        new XAttribute(CompressedName, wrapping.Compressed),
        new XAttribute(ScrambleKeyName, $"0x{wrapping.ScrambleKey:X8}"),
        content);

    /// <summary>The document of <paramref name="root"/>, after a comment that explains it.</summary>
    public static byte[] Write(string explanation, XElement root)
    {
        using var stream = new MemoryStream();
        using (var writer = XmlWriter.Create(stream, WriterSettings))
        {
            new XDocument(new XComment(explanation), root).Save(writer);
        }

        return stream.ToArray();
    }

    /// <summary>
    /// Reads a document whose root is named <paramref name="rootName"/>, handing the root's
    /// content to <paramref name="read"/>, which refuses with <see cref="Refusal"/>.
    /// </summary>
    /// <param name="xml">The whole file.</param>
    /// <param name="rootName">The name the root must have.</param>
    /// <param name="read">Reads the root, once how it wraps the records is read off it.</param>
    /// <param name="wrapping">How the client's own file wraps the records, or the default when the file is refused.</param>
    /// <returns>Why the file is refused, or null when it is not.</returns>
    public static string? TryRead(ReadOnlySpan<byte> xml, string rootName, Action<XElement> read, out EnvelopeWrapping wrapping)
    {
        var found = default(EnvelopeWrapping);
        var refusal = TryRead(xml, rootName, root =>
        {
            var fields = new Fields(root);
            found = new EnvelopeWrapping(fields.Boolean(CompressedName), fields.Number<uint>(ScrambleKeyName));
            fields.NoOthers();
            read(root);
        });
        wrapping = refusal is null ? found : default;
        return refusal;
    }

    /// <summary>
    /// Reads a document whose root is named <paramref name="rootName"/>, handing the root to
    /// <paramref name="read"/>, which refuses with <see cref="Refusal"/>.
    /// </summary>
    /// <param name="xml">The whole file.</param>
    /// <param name="rootName">The name the root must have.</param>
    /// <param name="read">Reads the root.</param>
    /// <returns>Why the file is refused, or null when it is not.</returns>
    public static string? TryRead(ReadOnlySpan<byte> xml, string rootName, Action<XElement> read)
    {
        try
        {
            var root = Load(xml).Root!;
            if (root.Name != rootName)
            {
                throw Refusal(root, $"the root is {root.Name}, not {rootName}");
            }

            read(root);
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

    /// <summary>The name of the root of <paramref name="xml"/>, read as every table's XML is read.</summary>
    /// <param name="xml">The whole file.</param>
    /// <param name="name">The root's name, or empty when the file is refused.</param>
    /// <returns>Why the file is refused, or null when it is not.</returns>
    public static string? TryReadRootName(ReadOnlySpan<byte> xml, out string name)
    {
        name = string.Empty;
        try
        {
            name = Load(xml).Root!.Name.ToString();
            return null;
        }
        catch (XmlException exception)
        {
            return $"it is not well-formed XML: {exception.Message}";
        }
    }

    /// <summary>The elements in <paramref name="parent"/>, every one named one of <paramref name="names"/> unless there are none; text is refused.</summary>
    public static List<XElement> Children(XElement parent, params string[] names)
    {
        var children = new List<XElement>();
        foreach (var node in parent.Nodes())
        {
            if (node is not XElement child)
            {
                throw Refusal(parent, $"{parent.Name} holds text, where it holds only elements");
            }

            if (names.Length != 0 && !names.Contains(child.Name.ToString()))
            {
                throw Refusal(child, $"{parent.Name} holds {child.Name}, where it holds only {string.Join(" or ", names)}");
            }

            children.Add(child);
        }

        return children;
    }

    /// <summary>
    /// The sections <paramref name="root"/> holds, which must be <paramref name="names"/>,
    /// in that order and nothing else, each without attributes.
    /// </summary>
    public static List<XElement> Sections(XElement root, params string[] names)
    {
        var sections = Children(root);
        if (!sections.Select(section => section.Name.ToString()).SequenceEqual(names))
        {
            throw Refusal(root, $"{root.Name} holds {string.Join(" and then ", names)}, and nothing else");
        }

        foreach (var section in sections)
        {
            new Fields(section).NoOthers();
        }

        return sections;
    }

    /// <summary>The member's name as an attribute: in camel case, as the JSON names it.</summary>
    public static string Name(string member) => JsonNamingPolicy.CamelCase.ConvertName(member);

    /// <summary>
    /// A number with a fraction as an attribute: the shortest decimal that reads back as it,
    /// or its bits in hexadecimal for one that is no finite number. <see cref="Fields.Single"/> reads it.
    /// </summary>
    public static string Text(float value) => float.IsFinite(value)
        ? value.ToString("R", CultureInfo.InvariantCulture)
        : $"0x{BitConverter.SingleToUInt32Bits(value):X8}";

    /// <summary>A refusal of what <paramref name="element"/> holds, naming its line.</summary>
    public static InvalidDataException Refusal(XElement element, string problem) =>
        new($"line {((IXmlLineInfo)element).LineNumber}: {problem}");

    private static XDocument Load(ReadOnlySpan<byte> xml)
    {
        using var stream = new MemoryStream(xml.ToArray(), writable: false);
        using var reader = XmlReader.Create(stream, ReaderSettings);
        return XDocument.Load(reader, LoadOptions.SetLineInfo);
    }

    /// <summary>Reads an element's attributes, each one once, and refuses any it was not asked for.</summary>
    public sealed class Fields(XElement element)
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

        public float Single(string name)
        {
            var text = Text(name);
            if (text.StartsWith("0x", StringComparison.Ordinal))
            {
                return BitConverter.UInt32BitsToSingle(Parse<uint>(name, text));
            }

            const NumberStyles Decimal = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent;
            return float.TryParse(text, Decimal, CultureInfo.InvariantCulture, out var value) && float.IsFinite(value)
                ? value
                : throw Refusal(element, $"{element.Name}'s {name} is {text}, which is no number its field holds");
        }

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
