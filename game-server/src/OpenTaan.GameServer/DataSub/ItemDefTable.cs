using System.Buffers;
using System.Buffers.Binary;
using OpenTaan.Protocol;
using OpenTaan.Protocol.Data;

namespace OpenTaan.GameServer.DataSub;

/// <summary>
/// An entry of the client's item table: the key the table files the item under, and the
/// item, written there.
/// </summary>
/// <param name="Key">The key the table files the item under: the one the client finds the item by. In the client's table, the item's id.</param>
/// <param name="ObjectKey">The key the record stream gives the item.</param>
/// <param name="Item">The item, of any of the item classes.</param>
public sealed record ItemEntry(uint Key, ushort ObjectKey, ItemDef Item);

/// <summary>The client's item table, every field of every record kept: every item of the client's game data.</summary>
/// <remarks>
/// <para>
/// The records are one map, a 32-bit count and then, for each entry, a 32-bit key and a new
/// object of one of the item classes: <see cref="ItemDef"/>, <see cref="ItemDefPart"/>,
/// <see cref="ItemDefCostume"/> or <see cref="ItemDefPartner"/>. An item holds the places of
/// its option groups, of its tree of data and, for the last two classes, of the pieces of its
/// costume; each place holds an object or a tree written there or names one written before
/// it. Reading the records and writing them again gives the same bytes.
/// </para>
/// <para>
/// The client finds an item by the key the map files it under. The table is told from others
/// by its content: the first entry must be an item. One that holds no items is read as one.
/// </para>
/// <para>
/// A table is refused when an entry is anything but a new item; when two entries have one
/// key, or two objects, or two trees; when a place names an object or a tree no place before
/// it holds, or an object of the other class; and when a tree nests deeper than
/// <see cref="DataNode.MaximumDepth"/>. The client's tables do none of these.
/// </para>
/// </remarks>
public sealed class ItemDefTable
{
    /// <summary>The table, as a refusal names it.</summary>
    internal const string Name = "the client's item table";

    private const int SmallestEntry = sizeof(uint) + RecordObject.HeaderSize + ItemDef.MinimumSize;

    // The classes of the items, each with how its fields are read.
    private static readonly ItemClass[] ItemClasses =
    [
        ItemClass.Of<ItemDef>(ItemDef.Read),
        ItemClass.Of<ItemDefPart>(ItemDefPart.Read),
        ItemClass.Of<ItemDefCostume>(ItemDefCostume.Read),
        ItemClass.Of<ItemDefPartner>(ItemDefPartner.Read),
    ];

    /// <summary>A table of <paramref name="items"/>.</summary>
    /// <param name="items">The map's entries, in order.</param>
    /// <exception cref="ArgumentException">The table is one the remarks refuse.</exception>
    public ItemDefTable(IReadOnlyList<ItemEntry> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        Items = items;
        if (Index.Check(items) is { } problem)
        {
            throw new ArgumentException(problem, nameof(items));
        }
    }

    private delegate ItemDef ItemReader(ref PacketReader reader, Places places);

    /// <summary>The map's entries, in order.</summary>
    public IReadOnlyList<ItemEntry> Items { get; }

    /// <summary>The names of the item classes, as the client registers them.</summary>
    internal static IEnumerable<string> ClassNames => ItemClasses.Select(itemClass => itemClass.Name);

    /// <summary>The table a refusal leaves: it holds nothing.</summary>
    internal static ItemDefTable Empty { get; } = new([]);

    /// <summary>Reads the table from its records, all of them: anything after the last one is refused.</summary>
    /// <param name="records">The records, as the client's own file holds them once taken out of it.</param>
    /// <param name="table">The table, or an empty one when the records are refused.</param>
    /// <returns>Why the records are refused, or null when they are not.</returns>
    public static string? TryRead(ReadOnlySpan<byte> records, out ItemDefTable table)
    {
        table = Empty;
        if (!Holds(records))
        {
            return ClientTables.NotHeld(Name, records);
        }

        var reader = new PacketReader(records);
        var places = new Places(records.Length);
        var items = reader.ReadList(SmallestEntry, places.Entry);
        var error = reader.Error != PacketError.None ? reader.Error
            : reader.Remaining != 0 ? PacketError.TrailingBytes
            : PacketError.None;
        var problem = places.Problem
            ?? (error != PacketError.None ? RecordObject.Describe(error, records.Length - reader.Remaining) : TryCreate(items, out table));
        return problem is null ? null : $"its records cannot be read as {Name}: {problem}";
    }

    /// <summary>
    /// Reads what this server uses of the items from a file of the table in any
    /// <see cref="ClientDataFormat"/>: the client's own, its XML, or the JSON of the items.
    /// </summary>
    /// <param name="file">The whole file.</param>
    /// <param name="items">The items, or none when the file is refused.</param>
    /// <returns>Why the file is refused, or null when it is not.</returns>
    /// <seealso cref="ToDefinitions"/>
    public static string? TryReadDefinitions(ReadOnlySpan<byte> file, out IReadOnlyList<ItemDefinition> items)
    {
        items = [];
        ItemDefTable table;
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
                if (ItemDefTableXml.TryRead(file, out table, out _) is { } xmlProblem)
                {
                    return xmlProblem;
                }

                break;
            case ClientDataFormat.Json:
                return ItemDefTableJson.TryRead(file, out items);
            default:
                return ClientDataFile.InNoFormat;
        }

        items = table.ToDefinitions();
        return null;
    }

    /// <summary>
    /// What this server uses of the items: each one by the key the client finds it by, with
    /// the kind of item it is, its category, what its abilities are drawn from, if it has any,
    /// and the soul points it gives, if it is an item for that, in the order of their keys.
    /// </summary>
    public IReadOnlyList<ItemDefinition> ToDefinitions()
    {
        // A place may name a group written in an item before it.
        var groups = Items.SelectMany(entry => entry.Item.OptionGroups)
            .Where(place => place.Written is not null)
            .ToDictionary(place => place.ObjectKey, place => RangesOf(place.Written!));
        return
        [
            .. Items.Select(entry => new ItemDefinition(
                entry.Key,
                (ItemType)entry.Item.Type,
                entry.Item.OptionGroups.Count > 0 ? [.. entry.Item.OptionGroups.Select(place => groups[place.ObjectKey])] : null,
                (ItemCategory)entry.Item.Field10,
                (ItemType)entry.Item.Type == ItemType.SoulPoints ? entry.Item.SoulPoints : null))
                .OrderBy(item => item.ItemId),
        ];

        static IReadOnlyList<OptionRange> RangesOf(ItemOptionGroupDef group) =>
        [
            .. group.Entries.Select(entry => new OptionRange(
                entry.Field00, BitConverter.UInt32BitsToSingle(entry.Field04), BitConverter.UInt32BitsToSingle(entry.Field08))),
        ];
    }

    /// <summary>The table's records, as the client's own file holds them.</summary>
    public byte[] ToRecords()
    {
        var destination = new ArrayBufferWriter<byte>();
        var writer = new PacketWriter(destination);
        writer.WriteList(Items, static (writer, entry) =>
        {
            writer.WriteUInt32(entry.Key);
            RecordObject.WriteHeader(writer, ClassOf(entry.Item).RegistryId, entry.ObjectKey);
            entry.Item.Write(writer);
        });
        return destination.WrittenSpan.ToArray();
    }

    /// <summary>The name of the class of <paramref name="item"/>, as the client registers it.</summary>
    internal static string ClassNameOf(ItemDef item) => ClassOf(item).Name;

    /// <summary>A table of <paramref name="items"/>, or why there is none.</summary>
    internal static string? TryCreate(IReadOnlyList<ItemEntry> items, out ItemDefTable table)
    {
        var problem = Index.Check(items);
        table = problem is null ? new ItemDefTable(items) : Empty;
        return problem;
    }

    // The count, then either no items or a first one after its key.
    internal static bool Holds(ReadOnlySpan<byte> records)
    {
        const int FirstHeader = sizeof(uint) + sizeof(uint);
        if (records.Length >= sizeof(uint) && BinaryPrimitives.ReadUInt32LittleEndian(records) == 0)
        {
            return true;
        }

        if (records.Length < FirstHeader)
        {
            return false;
        }

        var reader = new PacketReader(records[FirstHeader..]);
        var registryId = RecordObject.ReadClass(ref reader);
        reader.ReadUInt16();
        return reader.Error == PacketError.None && ItemClasses.Any(itemClass => itemClass.RegistryId == registryId);
    }

    private static ItemClass ClassOf(ItemDef item) => ItemClasses.First(itemClass => itemClass.Type == item.GetType());

    /// <summary>
    /// Reads the places of the records, saying what is wrong with one the client's tables never
    /// hold where the reader's error alone would not.
    /// </summary>
    /// <param name="length">How many bytes the records have, to say where a problem is.</param>
    internal sealed class Places(int length)
    {
        private static readonly ItemDef NoItem = new(0, string.Empty, 0, 0, 0, 0, 0, 0, 0, string.Empty, string.Empty, 0, 0, string.Empty, [], null);

        /// <summary>What is wrong with the records, where the reader's error does not say it.</summary>
        public string? Problem { get; private set; }

        /// <summary>Reads an entry of the map: its key, and a new item of one of the item classes.</summary>
        public ItemEntry Entry(ref PacketReader reader)
        {
            var key = reader.ReadUInt32();
            var registryId = RecordObject.ReadClass(ref reader);
            var itemClass = ItemClasses.FirstOrDefault(candidate => candidate.RegistryId == registryId);
            if (itemClass is null)
            {
                reader.Fail(PacketError.WrongRegistryId);
            }

            var objectKey = reader.ReadUInt16();
            var item = reader.Error == PacketError.None ? itemClass!.Read(ref reader, this) : NoItem;
            return new ItemEntry(key, objectKey, item);
        }

        /// <summary>Reads the place of an option group.</summary>
        public ObjectPlace<ItemOptionGroupDef> OptionGroup(ref PacketReader reader) =>
            RecordObject.ReadPlace(ref reader, ItemOptionGroupDef.Read);

        /// <summary>Reads the place of a piece of a costume.</summary>
        public ObjectPlace<ItemCostumeData> Costume(ref PacketReader reader) =>
            RecordObject.ReadPlace(ref reader, ItemCostumeData.Read);

        /// <summary>Reads the flag that says whether a tree follows, then the place of the tree when one does.</summary>
        public TreePlace? Tree(ref PacketReader reader)
        {
            var flag = reader.ReadByte();
            if (reader.Error != PacketError.None || flag == 0)
            {
                return null;
            }

            if (flag != 1)
            {
                Refuse(ref reader, $"the flag that ends at byte {Offset(reader)}, which says whether a tree follows it, is {flag}, not 0 or 1");
                return null;
            }

            var marker = reader.ReadUInt16();
            if (reader.Error == PacketError.None && marker is not (TreePlace.NewTree or TreePlace.TreeReadBefore))
            {
                Refuse(ref reader, $"the tree before byte {Offset(reader)} does not start as a tree does");
                return null;
            }

            var treeKey = reader.ReadUInt16();
            if (reader.Error != PacketError.None || marker == TreePlace.TreeReadBefore)
            {
                return new TreePlace(treeKey, Written: null);
            }

            var start = Offset(reader);
            var tree = DataNode.Read(ref reader);
            if (reader.Error == PacketError.UnexpectedValue)
            {
                // The only value a tree's reader refuses is a level past the deepest.
                Problem ??= $"the tree that starts at byte {start} nests more than {DataNode.MaximumDepth} deep";
            }

            return new TreePlace(treeKey, tree);
        }

        private void Refuse(ref PacketReader reader, string problem)
        {
            Problem ??= problem;
            reader.Fail(PacketError.UnexpectedValue);
        }

        private int Offset(PacketReader reader) => length - reader.Remaining;
    }

    // A class of the items, by the registry id its records name it by.
    private sealed record ItemClass(Type Type, string Name, uint RegistryId, ItemReader Read)
    {
        public static ItemClass Of<T>(ItemReader read)
            where T : ItemDef => new(typeof(T), WireIdentity<T>.Name, WireIdentity<T>.RegistryId, read);
    }

    // Files every object and every tree under its key in the order the records hold them, as
    // the client does, and refuses the tables the remarks refuse.
    private sealed class Index
    {
        private readonly Dictionary<ushort, object> _objects = [];
        private readonly HashSet<ushort> _trees = [];
        private readonly HashSet<uint> _keys = [];

        public static string? Check(IReadOnlyList<ItemEntry> items)
        {
            var index = new Index();
            return items.Select(index.Visit).FirstOrDefault(found => found is not null);
        }

        private static bool NestsDeeper(DataNode tree, int depth) =>
            depth > DataNode.MaximumDepth || tree.Children.Any(child => NestsDeeper(child, depth + 1));

        private string? Visit(ItemEntry entry)
        {
            ArgumentNullException.ThrowIfNull(entry);
            ArgumentNullException.ThrowIfNull(entry.Item);
            var item = entry.Item;
            if (!ItemClasses.Any(itemClass => itemClass.Type == item.GetType()))
            {
                return $"the item {item.Id} is of a class the client's table holds no item of";
            }

            if (!_keys.Add(entry.Key))
            {
                return $"two entries have the key {entry.Key}";
            }

            if (!_objects.TryAdd(entry.ObjectKey, item))
            {
                return $"two objects have the key {entry.ObjectKey}";
            }

            return item.OptionGroups.Select(group => Visit(group, "an option group")).FirstOrDefault(found => found is not null)
                ?? (item.Tree is { } tree ? Visit(tree) : null)
                ?? (item is ICostumedItem costumed
                    ? costumed.Costumes.Select(costume => Visit(costume, "a piece of a costume")).FirstOrDefault(found => found is not null)
                    : null);
        }

        private string? Visit<T>(ObjectPlace<T> place, string kind)
            where T : class
        {
            ArgumentNullException.ThrowIfNull(place);
            if (place.Written is { } written)
            {
                return _objects.TryAdd(place.ObjectKey, written) ? null : $"two objects have the key {place.ObjectKey}";
            }

            return !_objects.TryGetValue(place.ObjectKey, out var before) ? $"a place for {kind} names the key {place.ObjectKey}, which no object before it has"
                : before is not T ? $"a place for {kind} names the key {place.ObjectKey}, which an object of another class has"
                : null;
        }

        private string? Visit(TreePlace place)
        {
            if (place.Written is not { } tree)
            {
                return _trees.Contains(place.TreeKey) ? null : $"a place for a tree names the key {place.TreeKey}, which no tree before it has";
            }

            return NestsDeeper(tree, depth: 1) ? $"a tree nests more than {DataNode.MaximumDepth} deep"
                : _trees.Add(place.TreeKey) ? null
                : $"two trees have the key {place.TreeKey}";
        }
    }
}
