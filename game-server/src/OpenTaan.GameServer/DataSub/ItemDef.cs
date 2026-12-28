using OpenTaan.Protocol;

namespace OpenTaan.GameServer.DataSub;

/// <summary>
/// An item of the client's item table, every field of it kept, of the class the client's
/// other item classes extend: the table holds items such as letters, bingo materials,
/// rename cards and lottery tickets in it.
/// </summary>
/// <remarks>
/// A field named by where the client keeps it is one whose order and width are known, and
/// not its meaning. The fields are in the order the client reads them, which is not the
/// order of where it keeps them.
/// </remarks>
/// <param name="Id">The item's id.</param>
/// <param name="Name">Its name, as the client shows it; empty for some items.</param>
/// <param name="Field10">Whether a character wears it, and as what: see <see cref="ItemCategory"/>.</param>
/// <param name="Type">What kind of item it is, the word the client decides by what an item does: see <see cref="ItemType"/>.</param>
/// <param name="Field14">A 32-bit field.</param>
/// <param name="Field18">A 32-bit field.</param>
/// <param name="Field1C">A 16-bit field.</param>
/// <param name="Field1E">An 8-bit field.</param>
/// <param name="Field1F">An 8-bit field.</param>
/// <param name="Field20">A text, such as the name of a resource.</param>
/// <param name="Field30">A text, such as what the item is.</param>
/// <param name="SoulPoints">The soul points using it adds, for an item that adds them.</param>
/// <param name="Field28">A 32-bit field.</param>
/// <param name="Field2C">A text.</param>
/// <param name="OptionGroups">Its option groups, in order.</param>
/// <param name="Tree">Its tree of data, such as the bonuses it gives or the costume it dresses a character in, or null when it has none.</param>
[WireClass("ItemDef")]
public record ItemDef(
    uint Id,
    string Name,
    byte Field10,
    ushort Type,
    uint Field14,
    uint Field18,
    ushort Field1C,
    byte Field1E,
    byte Field1F,
    string Field20,
    string Field30,
    uint SoulPoints,
    uint Field28,
    string Field2C,
    IReadOnlyList<ObjectPlace<ItemOptionGroupDef>> OptionGroups,
    TreePlace? Tree)
{
    /// <summary>The fewest bytes its fields take: with empty texts, no option groups and no tree.</summary>
    /// <remarks>
    /// Six 32-bit values, the count of option groups among them; four texts, each a count;
    /// two 16-bit values; and four bytes, the flag that says whether a tree follows among them.
    /// </remarks>
    internal const int MinimumSize = (6 * sizeof(uint)) + (4 * sizeof(uint)) + (2 * sizeof(ushort)) + (4 * sizeof(byte));

    /// <summary>Reads its fields, its places by <paramref name="places"/>.</summary>
    internal static ItemDef Read(ref PacketReader reader, ItemDefTable.Places places) => new(
        Id: reader.ReadUInt32(),
        Name: reader.ReadUtf16String(),
        Field10: reader.ReadByte(),
        Type: reader.ReadUInt16(),
        Field14: reader.ReadUInt32(),
        Field18: reader.ReadUInt32(),
        Field1C: reader.ReadUInt16(),
        Field1E: reader.ReadByte(),
        Field1F: reader.ReadByte(),
        Field20: reader.ReadUtf16String(),
        Field30: reader.ReadUtf16String(),
        SoulPoints: reader.ReadUInt32(),
        Field28: reader.ReadUInt32(),
        Field2C: reader.ReadUtf16String(),
        OptionGroups: reader.ReadList(RecordObject.SmallestPlace, places.OptionGroup),
        Tree: places.Tree(ref reader));

    /// <summary>Writes its fields as the reader of its class reads them.</summary>
    internal virtual void Write(PacketWriter writer)
    {
        writer.WriteUInt32(Id);
        writer.WriteUtf16String(Name);
        writer.WriteByte(Field10);
        writer.WriteUInt16(Type);
        writer.WriteUInt32(Field14);
        writer.WriteUInt32(Field18);
        writer.WriteUInt16(Field1C);
        writer.WriteByte(Field1E);
        writer.WriteByte(Field1F);
        writer.WriteUtf16String(Field20);
        writer.WriteUtf16String(Field30);
        writer.WriteUInt32(SoulPoints);
        writer.WriteUInt32(Field28);
        writer.WriteUtf16String(Field2C);
        writer.WriteList(OptionGroups, static (writer, group) =>
            RecordObject.WritePlace(writer, group, static (writer, group) => group.Write(writer)));
        TreePlace.WriteOptional(writer, Tree);
    }
}

/// <summary>
/// An item of the client's item table that a character wears, such as clothes, a hat or a
/// ring, every field of it kept: those of every item, then four of its own.
/// </summary>
/// <remarks>A field named by where the client keeps it is one whose order and width are known, and not its meaning.</remarks>
[WireClass("ItemDefPart")]
public record ItemDefPart : ItemDef
{
    /// <summary>A worn item with the fields of <paramref name="item"/>, then its own.</summary>
    /// <param name="item">The fields of every item.</param>
    /// <param name="field44">An 8-bit field.</param>
    /// <param name="field46">A 16-bit field.</param>
    /// <param name="field48">A 16-bit field.</param>
    /// <param name="field4A">A 16-bit field.</param>
    public ItemDefPart(ItemDef item, byte field44, ushort field46, ushort field48, ushort field4A)
        : base(item ?? throw new ArgumentNullException(nameof(item)))
    {
        Field44 = field44;
        Field46 = field46;
        Field48 = field48;
        Field4A = field4A;
    }

    /// <summary>An 8-bit field.</summary>
    public byte Field44 { get; init; }

    /// <summary>A 16-bit field.</summary>
    public ushort Field46 { get; init; }

    /// <summary>A 16-bit field.</summary>
    public ushort Field48 { get; init; }

    /// <summary>A 16-bit field.</summary>
    public ushort Field4A { get; init; }

    /// <summary>Reads its fields, its places by <paramref name="places"/>.</summary>
    internal static new ItemDefPart Read(ref PacketReader reader, ItemDefTable.Places places) =>
        new(ItemDef.Read(ref reader, places), reader.ReadByte(), reader.ReadUInt16(), reader.ReadUInt16(), reader.ReadUInt16());

    /// <inheritdoc/>
    internal override void Write(PacketWriter writer)
    {
        base.Write(writer);
        writer.WriteByte(Field44);
        writer.WriteUInt16(Field46);
        writer.WriteUInt16(Field48);
        writer.WriteUInt16(Field4A);
    }
}

/// <summary>
/// An item of the client's item table that dresses a character in a whole costume, every
/// field of it kept: those of a worn item, then the pieces of the costume.
/// </summary>
[WireClass("ItemDefCostume")]
public sealed record ItemDefCostume : ItemDefPart, ICostumedItem
{
    /// <summary>A costume with the fields of <paramref name="part"/>, then <paramref name="costumes"/>.</summary>
    /// <param name="part">The fields of a worn item.</param>
    /// <param name="costumes">The pieces of the costume, in order.</param>
    public ItemDefCostume(ItemDefPart part, IReadOnlyList<ObjectPlace<ItemCostumeData>> costumes)
        : base(part ?? throw new ArgumentNullException(nameof(part)))
    {
        Costumes = costumes ?? throw new ArgumentNullException(nameof(costumes));
    }

    /// <summary>The pieces of the costume, in order.</summary>
    public IReadOnlyList<ObjectPlace<ItemCostumeData>> Costumes { get; init; }

    /// <summary>Reads its fields, its places by <paramref name="places"/>.</summary>
    internal static new ItemDefCostume Read(ref PacketReader reader, ItemDefTable.Places places) =>
        new(ItemDefPart.Read(ref reader, places), ICostumedItem.ReadCostumes(ref reader, places));

    /// <inheritdoc/>
    internal override void Write(PacketWriter writer)
    {
        base.Write(writer);
        ICostumedItem.WriteCostumes(writer, Costumes);
    }
}

/// <summary>
/// An item of the client's item table that is a partner, as the client's class names it,
/// every field of it kept: those of a worn item, then pieces of a costume, which the
/// client reads as it reads those of an <see cref="ItemDefCostume"/>.
/// </summary>
[WireClass("ItemDefPartner")]
public sealed record ItemDefPartner : ItemDefPart, ICostumedItem
{
    /// <summary>A partner with the fields of <paramref name="part"/>, then <paramref name="costumes"/>.</summary>
    /// <param name="part">The fields of a worn item.</param>
    /// <param name="costumes">The pieces of its costume, in order.</param>
    public ItemDefPartner(ItemDefPart part, IReadOnlyList<ObjectPlace<ItemCostumeData>> costumes)
        : base(part ?? throw new ArgumentNullException(nameof(part)))
    {
        Costumes = costumes ?? throw new ArgumentNullException(nameof(costumes));
    }

    /// <summary>The pieces of its costume, in order.</summary>
    public IReadOnlyList<ObjectPlace<ItemCostumeData>> Costumes { get; init; }

    /// <summary>Reads its fields, its places by <paramref name="places"/>.</summary>
    internal static new ItemDefPartner Read(ref PacketReader reader, ItemDefTable.Places places) =>
        new(ItemDefPart.Read(ref reader, places), ICostumedItem.ReadCostumes(ref reader, places));

    /// <inheritdoc/>
    internal override void Write(PacketWriter writer)
    {
        base.Write(writer);
        ICostumedItem.WriteCostumes(writer, Costumes);
    }
}

/// <summary>
/// An item of one of the two classes that end with pieces of a costume, read and written
/// alike: <see cref="ItemDefCostume"/> and <see cref="ItemDefPartner"/>. Neither extends the
/// other in the client.
/// </summary>
internal interface ICostumedItem
{
    /// <summary>The pieces of the costume, in order.</summary>
    IReadOnlyList<ObjectPlace<ItemCostumeData>> Costumes { get; }

    /// <summary>Reads the pieces, after the fields of a worn item.</summary>
    static ObjectPlace<ItemCostumeData>[] ReadCostumes(ref PacketReader reader, ItemDefTable.Places places) =>
        reader.ReadList(RecordObject.SmallestPlace, places.Costume);

    /// <summary>Writes the pieces as <see cref="ReadCostumes"/> reads them.</summary>
    static void WriteCostumes(PacketWriter writer, IReadOnlyList<ObjectPlace<ItemCostumeData>> costumes) =>
        writer.WriteList(costumes, static (writer, costume) =>
            RecordObject.WritePlace(writer, costume, static (writer, costume) => costume.Write(writer)));
}
