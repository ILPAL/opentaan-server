using System.Xml;
using System.Xml.Linq;
using OpenTaan.Protocol;
using OpenTaan.Protocol.Data;
using static OpenTaan.GameServer.DataSub.ClientDataXml;

namespace OpenTaan.GameServer.DataSub;

/// <summary>
/// The XML of the client's item table: every field of every record, and how the client's
/// own file wraps them, so that it converts back to that file.
/// </summary>
/// <remarks>
/// <para>
/// The root, <c>ItemDefTable</c>, says how the client's own file wraps the records, as
/// <see cref="ClientDataXml"/> has it. In it, <c>Items</c> holds the map's entries in order,
/// each an element named by the item's class: <c>ItemDef</c>, <c>ItemDefPart</c>,
/// <c>ItemDefCostume</c> or <c>ItemDefPartner</c>. An item holds, in this order, its option
/// groups, each an <c>OptionGroup</c> of <c>Entry</c> elements; then its tree, a <c>Tree</c>
/// whose one element is the tree's root, written as plain XML; then, for the last two
/// classes, the pieces of its costume, each a <c>Costume</c>. A place that names an object
/// or a tree written before it is an <c>OptionGroupRef</c>, a <c>CostumeRef</c> or a
/// <c>TreeRef</c>, naming it by its <c>objectKey</c> or <c>treeKey</c>.
/// </para>
/// <para>
/// In plain XML, a node of a tree is an element named by its tag, with its attributes, and
/// with either its text or its children. Writing refuses a tree that plain XML cannot hold
/// as it is: one with a tag or an attribute name XML does not take, two attributes of one
/// name, text beside children, text only of white space, or a carriage return in its text.
/// </para>
/// <para>
/// An entry's <c>key</c> is written only where it differs from its item's <c>id</c>. An
/// object's <c>objectKey</c>, and a tree's <c>treeKey</c>, is written where it differs from
/// its place among the objects, or the trees, written, in the order the records hold them,
/// from 0, and wherever a reference names it, so that the reference reads by itself; when
/// not there, they are read as those.
/// </para>
/// </remarks>
public static class ItemDefTableXml
{
    private const string OptionGroupElement = "OptionGroup";
    private const string OptionGroupRefElement = "OptionGroupRef";
    private const string EntryElement = "Entry";
    private const string TreeElement = "Tree";
    private const string TreeRefElement = "TreeRef";
    private const string CostumeElement = "Costume";
    private const string CostumeRefElement = "CostumeRef";

    private const string Explanation =
        " The client's item table, every field of every record, so that it converts back to the client's own file."
        + " Each item is named by its class and holds its option groups, then its tree in plain XML, then the pieces of its costume."
        + " A field named by an offset is one whose meaning is not known."
        + " A key is written only where it differs from its item's id; an objectKey or a treeKey where it differs from"
        + " the object's or the tree's place among those written, from 0, and wherever a reference names it. ";

    private static readonly string KeyName = Name(nameof(ItemEntry.Key));
    private static readonly string ObjectKeyName = Name(nameof(ItemEntry.ObjectKey));
    private static readonly string TreeKeyName = Name(nameof(TreePlace.TreeKey));
    private static readonly string IdName = Name(nameof(ItemDef.Id));

    private static readonly string ItemDefElement = WireIdentity<ItemDef>.Name;
    private static readonly string ItemDefPartElement = WireIdentity<ItemDefPart>.Name;
    private static readonly string ItemDefCostumeElement = WireIdentity<ItemDefCostume>.Name;

    private static readonly string[] ItemElements = [.. ItemDefTable.ClassNames];
    private static readonly string[] ItemChildren = [OptionGroupElement, OptionGroupRefElement, TreeElement, TreeRefElement];
    private static readonly string[] CostumedItemChildren = [.. ItemChildren, CostumeElement, CostumeRefElement];

    /// <summary>The XML of <paramref name="table"/>, whose own file wraps its records as <paramref name="wrapping"/> says.</summary>
    /// <exception cref="ArgumentException">A text holds a character XML cannot, or a tree is one plain XML cannot hold as it is.</exception>
    public static byte[] Write(ItemDefTable table, EnvelopeWrapping wrapping)
    {
        ArgumentNullException.ThrowIfNull(table);
        var writer = new Writer(table);
        var items = new XElement(nameof(ItemDefTable.Items), table.Items.Select(writer.Entry).ToList());
        return ClientDataXml.Write(Explanation, Root(nameof(ItemDefTable), wrapping, items));
    }

    /// <summary>Reads the table, and how its own file wraps its records.</summary>
    /// <param name="xml">The whole file.</param>
    /// <param name="table">The table, or an empty one when the file is refused.</param>
    /// <param name="wrapping">How the client's own file wraps the records.</param>
    /// <returns>Why the file is refused, or null when it is not.</returns>
    public static string? TryRead(ReadOnlySpan<byte> xml, out ItemDefTable table, out EnvelopeWrapping wrapping)
    {
        var read = ItemDefTable.Empty;
        var problem = ClientDataXml.TryRead(xml, nameof(ItemDefTable), root =>
        {
            var section = Sections(root, nameof(ItemDefTable.Items))[0];
            var reader = new Reader();
            var items = Children(section, ItemElements).Select(reader.Entry).ToList();
            if (ItemDefTable.TryCreate(items, out read) is { } invalid)
            {
                throw Refusal(root, invalid);
            }
        }, out wrapping);
        table = read;
        return problem;
    }

    private static XAttribute Field(string member, object value) => new(Name(member), value);

    // Writes the places in the order the records hold them, counting the objects and the
    // trees written.
    private sealed class Writer
    {
        private readonly HashSet<ushort> _namedObjects = [];
        private readonly HashSet<ushort> _namedTrees = [];
        private int _objects;
        private int _trees;

        public Writer(ItemDefTable table)
        {
            foreach (var item in table.Items.Select(entry => entry.Item))
            {
                _namedObjects.UnionWith(item.OptionGroups.Where(group => group.Written is null).Select(group => group.ObjectKey));
                if (item.Tree is { Written: null } named)
                {
                    _namedTrees.Add(named.TreeKey);
                }

                if (item is ICostumedItem costumed)
                {
                    _namedObjects.UnionWith(costumed.Costumes.Where(costume => costume.Written is null).Select(costume => costume.ObjectKey));
                }
            }
        }

        public XElement Entry(ItemEntry entry)
        {
            var item = entry.Item;
            var element = new XElement(
                ItemDefTable.ClassNameOf(item),
                entry.Key != item.Id ? new XAttribute(KeyName, entry.Key) : null,
                ObjectKeyOf(entry.ObjectKey),
                new XAttribute(IdName, item.Id),
                Field(nameof(ItemDef.Name), item.Name),
                Field(nameof(ItemDef.Field10), item.Field10),
                Field(nameof(ItemDef.Type), item.Type),
                Field(nameof(ItemDef.Field14), item.Field14),
                Field(nameof(ItemDef.Field18), item.Field18),
                Field(nameof(ItemDef.Field1C), item.Field1C),
                Field(nameof(ItemDef.Field1E), item.Field1E),
                Field(nameof(ItemDef.Field1F), item.Field1F),
                Field(nameof(ItemDef.Field20), item.Field20),
                Field(nameof(ItemDef.Field30), item.Field30),
                Field(nameof(ItemDef.SoulPoints), item.SoulPoints),
                Field(nameof(ItemDef.Field28), item.Field28),
                Field(nameof(ItemDef.Field2C), item.Field2C));
            if (item is ItemDefPart part)
            {
                element.Add(
                    Field(nameof(ItemDefPart.Field44), part.Field44),
                    Field(nameof(ItemDefPart.Field46), part.Field46),
                    Field(nameof(ItemDefPart.Field48), part.Field48),
                    Field(nameof(ItemDefPart.Field4A), part.Field4A));
            }

            element.Add(item.OptionGroups.Select(OptionGroup).ToList());
            if (item.Tree is { } tree)
            {
                element.Add(Tree(tree, item.Id));
            }

            if (item is ICostumedItem costumed)
            {
                element.Add(costumed.Costumes.Select(Costume).ToList());
            }

            return element;
        }

        private static string? NotPlain(DataNode node)
        {
            if (!IsName(node.Tag))
            {
                return $"the tag \"{node.Tag}\" is no XML name";
            }

            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var attribute in node.Attributes)
            {
                if (!IsName(attribute.Name) || attribute.Name == "xmlns")
                {
                    return $"its node {node.Tag} has an attribute named \"{attribute.Name}\", which is no XML name for one";
                }

                if (!names.Add(attribute.Name))
                {
                    return $"its node {node.Tag} has two attributes named {attribute.Name}";
                }
            }

            return node.Text.Length == 0 ? node.Children.Select(NotPlain).FirstOrDefault(found => found is not null)
                : node.Children.Count != 0 ? $"its node {node.Tag} has both text and children"
                : string.IsNullOrWhiteSpace(node.Text) ? $"the text of its node {node.Tag} is only white space, which XML does not keep"
                : node.Text.Contains('\r', StringComparison.Ordinal) ? $"the text of its node {node.Tag} holds a carriage return, which XML text does not keep"
                : null;
        }

        private static bool IsName(string name) =>
            name.Length != 0 && XmlConvert.IsStartNCNameChar(name[0]) && name.All(XmlConvert.IsNCNameChar);

        private static XElement Plain(DataNode node) => new(
            node.Tag,
            node.Attributes.Select(attribute => new XAttribute(attribute.Name, attribute.Value)),
            node.Children.Count != 0 ? (object)node.Children.Select(Plain).ToList() : node.Text.Length != 0 ? node.Text : null);

        private XElement OptionGroup(ObjectPlace<ItemOptionGroupDef> place)
        {
            if (place.Written is not { } group)
            {
                return new XElement(OptionGroupRefElement, new XAttribute(ObjectKeyName, place.ObjectKey));
            }

            return new XElement(
                OptionGroupElement,
                ObjectKeyOf(place.ObjectKey),
                group.Entries.Select(entry => new XElement(
                    EntryElement,
                    Field(nameof(ItemOptionGroupEntry.Field00), entry.Field00),
                    Field(nameof(ItemOptionGroupEntry.Field04), entry.Field04),
                    Field(nameof(ItemOptionGroupEntry.Field08), entry.Field08))).ToList());
        }

        private XElement Costume(ObjectPlace<ItemCostumeData> place)
        {
            if (place.Written is not { } costume)
            {
                return new XElement(CostumeRefElement, new XAttribute(ObjectKeyName, place.ObjectKey));
            }

            return new XElement(
                CostumeElement,
                ObjectKeyOf(place.ObjectKey),
                Field(nameof(ItemCostumeData.Field08), costume.Field08),
                Field(nameof(ItemCostumeData.Field0C), costume.Field0C),
                Field(nameof(ItemCostumeData.Field10), costume.Field10),
                Field(nameof(ItemCostumeData.Field14), costume.Field14),
                Field(nameof(ItemCostumeData.Field18), costume.Field18));
        }

        private XElement Tree(TreePlace place, uint itemId)
        {
            if (place.Written is not { } tree)
            {
                return new XElement(TreeRefElement, new XAttribute(TreeKeyName, place.TreeKey));
            }

            if (NotPlain(tree) is { } problem)
            {
                throw new ArgumentException($"The tree of the item {itemId} is not one plain XML can hold as it is: {problem}.");
            }

            var written = _trees++;
            return new XElement(
                TreeElement,
                place.TreeKey != written || _namedTrees.Contains(place.TreeKey) ? new XAttribute(TreeKeyName, place.TreeKey) : null,
                Plain(tree));
        }

        private XAttribute? ObjectKeyOf(ushort objectKey)
        {
            var written = _objects++;
            return objectKey != written || _namedObjects.Contains(objectKey) ? new XAttribute(ObjectKeyName, objectKey) : null;
        }
    }

    // Reads the places in the order the records hold them, counting the objects and the
    // trees written.
    private sealed class Reader
    {
        private int _objects;
        private int _trees;

        public ItemEntry Entry(XElement element)
        {
            var fields = new Fields(element);
            var objectKey = Counted(element, fields, ObjectKeyName, ref _objects, "an object");
            var id = fields.Number<uint>(IdName);
            var key = fields.OptionalNumber<uint>(KeyName) ?? id;
            var costumed = element.Name != ItemDefElement && element.Name != ItemDefPartElement;
            var children = Children(element, costumed ? CostumedItemChildren : ItemChildren);
            InOrder(element, children);

            var item = new ItemDef(
                Id: id,
                Name: fields.Text(Name(nameof(ItemDef.Name))),
                Field10: fields.Number<byte>(Name(nameof(ItemDef.Field10))),
                Type: fields.Number<ushort>(Name(nameof(ItemDef.Type))),
                Field14: fields.Number<uint>(Name(nameof(ItemDef.Field14))),
                Field18: fields.Number<uint>(Name(nameof(ItemDef.Field18))),
                Field1C: fields.Number<ushort>(Name(nameof(ItemDef.Field1C))),
                Field1E: fields.Number<byte>(Name(nameof(ItemDef.Field1E))),
                Field1F: fields.Number<byte>(Name(nameof(ItemDef.Field1F))),
                Field20: fields.Text(Name(nameof(ItemDef.Field20))),
                Field30: fields.Text(Name(nameof(ItemDef.Field30))),
                SoulPoints: fields.Number<uint>(Name(nameof(ItemDef.SoulPoints))),
                Field28: fields.Number<uint>(Name(nameof(ItemDef.Field28))),
                Field2C: fields.Text(Name(nameof(ItemDef.Field2C))),
                OptionGroups: [.. children.Where(child => Stage(child) == 0).Select(OptionGroup)],
                Tree: children.Where(child => Stage(child) == 1).Select(Tree).SingleOrDefault());
            if (element.Name != ItemDefElement)
            {
                var part = new ItemDefPart(
                    item,
                    fields.Number<byte>(Name(nameof(ItemDefPart.Field44))),
                    fields.Number<ushort>(Name(nameof(ItemDefPart.Field46))),
                    fields.Number<ushort>(Name(nameof(ItemDefPart.Field48))),
                    fields.Number<ushort>(Name(nameof(ItemDefPart.Field4A))));
                ObjectPlace<ItemCostumeData>[] costumes = [.. children.Where(child => Stage(child) == 2).Select(Costume)];
                item = element.Name == ItemDefPartElement ? part
                    : element.Name == ItemDefCostumeElement ? new ItemDefCostume(part, costumes)
                    : new ItemDefPartner(part, costumes);
            }

            fields.NoOthers();
            return new ItemEntry(key, objectKey, item);
        }

        // Where a child of an item stands: its option groups, then its tree, then its pieces of
        // a costume.
        private static int Stage(XElement child) => child.Name.ToString() switch
        {
            OptionGroupElement or OptionGroupRefElement => 0,
            TreeElement or TreeRefElement => 1,
            _ => 2,
        };

        private static void InOrder(XElement item, List<XElement> children)
        {
            for (var index = 1; index < children.Count; index++)
            {
                var (before, here) = (Stage(children[index - 1]), Stage(children[index]));
                if (here < before)
                {
                    throw Refusal(children[index], $"{item.Name} holds its option groups, then its tree, then the pieces of its costume, in that order");
                }

                if (here == 1 && before == 1)
                {
                    throw Refusal(children[index], $"{item.Name} holds one {TreeElement} or {TreeRefElement} at most");
                }
            }
        }

        // The key of an object or a tree written here: the one the element gives, or its
        // place among those written.
        private static ushort Counted(XElement element, Fields fields, string name, ref int count, string kind)
        {
            var written = count++;
            return fields.OptionalNumber<ushort>(name)
                ?? (written <= ushort.MaxValue ? (ushort)written
                    : throw Refusal(element, $"{kind} after the first {ushort.MaxValue + 1} needs its {name}"));
        }

        // The key a reference names; it has no other field and holds nothing.
        private static ushort Named(XElement element, string name)
        {
            var fields = new Fields(element);
            var key = fields.Number<ushort>(name);
            fields.NoOthers();
            if (Children(element) is [var held, ..])
            {
                throw Refusal(held, $"{element.Name} holds {held.Name}, where it holds nothing");
            }

            return key;
        }

        // A node of a tree, `depth` levels down from its root, from its element in plain XML.
        private static DataNode Node(XElement element, int depth)
        {
            if (depth > DataNode.MaximumDepth)
            {
                throw Refusal(element, $"a tree nests more than {DataNode.MaximumDepth} deep");
            }

            if (element.Name.Namespace != XNamespace.None)
            {
                throw Refusal(element, $"{element.Name} is in a namespace, where no node of a tree is");
            }

            if (element.Attributes().FirstOrDefault(attribute => attribute.IsNamespaceDeclaration || attribute.Name.Namespace != XNamespace.None) is { } namespaced)
            {
                throw Refusal(element, $"{element.Name.LocalName} has {namespaced.Name}, which is of a namespace, where no node of a tree has one");
            }

            var attributes = element.Attributes().Select(attribute => new NamedValue(attribute.Name.LocalName, attribute.Value)).ToList();
            var children = element.Elements().ToList();
            if (children.Count == 0)
            {
                return new DataNode(element.Name.LocalName, element.Value, attributes, []);
            }

            if (element.Nodes().Any(node => node is XText))
            {
                throw Refusal(element, $"{element.Name.LocalName} holds both text and nodes, where a node of a tree holds either");
            }

            return new DataNode(element.Name.LocalName, string.Empty, attributes, [.. children.Select(child => Node(child, depth + 1))]);
        }

        private ObjectPlace<ItemOptionGroupDef> OptionGroup(XElement element)
        {
            if (element.Name == OptionGroupRefElement)
            {
                return new ObjectPlace<ItemOptionGroupDef>(Named(element, ObjectKeyName), Written: null);
            }

            var fields = new Fields(element);
            var objectKey = Counted(element, fields, ObjectKeyName, ref _objects, "an object");
            fields.NoOthers();
            var entries = Children(element, EntryElement).Select(entry =>
            {
                var values = new Fields(entry);
                var read = new ItemOptionGroupEntry(
                    values.Number<byte>(Name(nameof(ItemOptionGroupEntry.Field00))),
                    values.Number<uint>(Name(nameof(ItemOptionGroupEntry.Field04))),
                    values.Number<uint>(Name(nameof(ItemOptionGroupEntry.Field08))));
                values.NoOthers();
                if (Children(entry) is [var held, ..])
                {
                    throw Refusal(held, $"{EntryElement} holds {held.Name}, where it holds nothing");
                }

                return read;
            }).ToList();
            return new ObjectPlace<ItemOptionGroupDef>(objectKey, new ItemOptionGroupDef(entries));
        }

        private ObjectPlace<ItemCostumeData> Costume(XElement element)
        {
            if (element.Name == CostumeRefElement)
            {
                return new ObjectPlace<ItemCostumeData>(Named(element, ObjectKeyName), Written: null);
            }

            var fields = new Fields(element);
            var objectKey = Counted(element, fields, ObjectKeyName, ref _objects, "an object");
            var costume = new ItemCostumeData(
                fields.Number<byte>(Name(nameof(ItemCostumeData.Field08))),
                fields.Text(Name(nameof(ItemCostumeData.Field0C))),
                fields.Text(Name(nameof(ItemCostumeData.Field10))),
                fields.Text(Name(nameof(ItemCostumeData.Field14))),
                fields.Text(Name(nameof(ItemCostumeData.Field18))));
            fields.NoOthers();
            if (Children(element) is [var held, ..])
            {
                throw Refusal(held, $"{CostumeElement} holds {held.Name}, where it holds nothing");
            }

            return new ObjectPlace<ItemCostumeData>(objectKey, costume);
        }

        private TreePlace Tree(XElement element)
        {
            if (element.Name == TreeRefElement)
            {
                return new TreePlace(Named(element, TreeKeyName), Written: null);
            }

            var fields = new Fields(element);
            var treeKey = Counted(element, fields, TreeKeyName, ref _trees, "a tree");
            fields.NoOthers();
            return Children(element) is [var root]
                ? new TreePlace(treeKey, Node(root, depth: 1))
                : throw Refusal(element, $"{TreeElement} holds one element, the root of the tree");
        }
    }
}
