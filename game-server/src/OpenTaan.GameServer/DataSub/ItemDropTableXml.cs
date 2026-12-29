using System.Xml.Linq;
using OpenTaan.Protocol.Data;
using static OpenTaan.GameServer.DataSub.ClientDataXml;

namespace OpenTaan.GameServer.DataSub;

/// <summary>
/// The XML of the client's item drop table: every field of every record, and how the
/// client's own file wraps them, so that it converts back to that file.
/// </summary>
/// <remarks>
/// <para>
/// The root, <c>ItemDropTable</c>, says how the client's own file wraps the records, as
/// <see cref="ClientDataXml"/> has it. In it, <c>Items</c> holds an <c>Item</c> for each
/// definition and then <c>Drops</c> a <c>Drop</c> for each row, in order. An item's
/// <c>key</c> and <c>objectKey</c> are written only where they differ from what the client's
/// table gives them, its <c>itemId</c> and its place among the items, and are read as those
/// when they are not there.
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

    /// <summary>The XML of <paramref name="table"/>, whose own file wraps its records as <paramref name="wrapping"/> says.</summary>
    /// <exception cref="ArgumentException">A text holds a character XML cannot.</exception>
    public static byte[] Write(ItemDropTable table, EnvelopeWrapping wrapping)
    {
        ArgumentNullException.ThrowIfNull(table);
        return ClientDataXml.Write(Explanation, Root(
            nameof(ItemDropTable),
            wrapping,
            new XElement(nameof(ItemDropTable.Items), table.Items.Select(ElementOf)),
            new XElement(nameof(ItemDropTable.Drops), table.Drops.Select(ElementOf))));
    }

    /// <summary>Reads the table, and how its own file wraps its records.</summary>
    /// <param name="xml">The whole file.</param>
    /// <param name="table">The table, or an empty one when the file is refused.</param>
    /// <param name="wrapping">How the client's own file wraps the records.</param>
    /// <returns>Why the file is refused, or null when it is not.</returns>
    public static string? TryRead(ReadOnlySpan<byte> xml, out ItemDropTable table, out EnvelopeWrapping wrapping)
    {
        ItemDropTable read = new([], []);
        var problem = ClientDataXml.TryRead(xml, nameof(ItemDropTable), root =>
        {
            var sections = Sections(root, nameof(ItemDropTable.Items), nameof(ItemDropTable.Drops));
            read = new ItemDropTable(
                [.. Children(sections[0], ItemElement).Select(ItemOf)],
                [.. Children(sections[1], DropElement).Select(DropOf)]);
        }, out wrapping);
        table = read;
        return problem;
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
}
