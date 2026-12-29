using System.Xml.Linq;
using OpenTaan.Protocol.Data;
using static OpenTaan.GameServer.DataSub.ClientDataXml;

namespace OpenTaan.GameServer.DataSub;

/// <summary>
/// The XML of the client's item option table: every field of every record, and how the
/// client's own file wraps them, so that it converts back to that file.
/// </summary>
/// <remarks>
/// The root, <c>OptionTable</c>, says how the client's own file wraps the records, as
/// <see cref="ClientDataXml"/> has it. In it, <c>Options</c> holds an <c>Option</c> for each
/// ability, <c>Groups</c> a <c>Group</c> for each group, with an <c>Entry</c> for each of its
/// abilities, and <c>Sets</c> a <c>Set</c> for each set, with an <c>Ability</c> for each of
/// its own. An ability's <c>key</c> is written only where it differs from its <c>type</c>, and
/// an <c>objectKey</c> only where it differs from the object's place among the objects
/// written, from 0; they are read as those when they are not there.
/// </remarks>
public static class OptionTableXml
{
    private const string OptionElement = "Option";
    private const string GroupElement = "Group";
    private const string EntryElement = "Entry";
    private const string SetElement = "Set";
    private const string AbilityElement = "Ability";

    // An entry of a group, whose record names its fields by where the client keeps them.
    private const string EntryType = "type";
    private const string EntryFrom = "from";
    private const string EntryTo = "to";

    private const string Explanation =
        " The client's item option table, every field of every record, so that it converts back to the client's own file."
        + " A field named by an offset is one whose meaning is not known."
        + " A key of an option and an objectKey are written only where they differ from the option's type and the object's place among the objects written. ";

    private static readonly string ObjectKeyName = Name(nameof(ItemOptionDef.ObjectKey));

    /// <summary>The XML of <paramref name="table"/>, whose own file wraps its records as <paramref name="wrapping"/> says.</summary>
    /// <exception cref="ArgumentException">A text holds a character XML cannot.</exception>
    public static byte[] Write(OptionTable table, EnvelopeWrapping wrapping)
    {
        ArgumentNullException.ThrowIfNull(table);
        var writer = new Writer();
        return ClientDataXml.Write(Explanation, Root(
            nameof(OptionTable),
            wrapping,
            new XElement(nameof(OptionTable.Options), table.Options.Select(writer.Option).ToList()),
            new XElement(nameof(OptionTable.Groups), table.Groups.Select(writer.Group).ToList()),
            new XElement(nameof(OptionTable.Sets), table.Sets.Select(writer.Set).ToList())));
    }

    /// <summary>Reads the table, and how its own file wraps its records.</summary>
    /// <param name="xml">The whole file.</param>
    /// <param name="table">The table, or an empty one when the file is refused.</param>
    /// <param name="wrapping">How the client's own file wraps the records.</param>
    /// <returns>Why the file is refused, or null when it is not.</returns>
    public static string? TryRead(ReadOnlySpan<byte> xml, out OptionTable table, out EnvelopeWrapping wrapping)
    {
        var read = OptionTable.Empty;
        var problem = ClientDataXml.TryRead(xml, nameof(OptionTable), root =>
        {
            var reader = new Reader();
            var sections = Sections(root, nameof(OptionTable.Options), nameof(OptionTable.Groups), nameof(OptionTable.Sets));
            read = new OptionTable(
                [.. Children(sections[0], OptionElement).Select(reader.Option)],
                [.. Children(sections[1], GroupElement).Select(reader.Group)],
                [.. Children(sections[2], SetElement).Select(reader.Set)]);
        }, out wrapping);
        table = read;
        return problem;
    }

    private static XAttribute Field(string member, object value) => new(Name(member), value);

    // Writes the objects in the order the records hold them, counting them.
    private sealed class Writer
    {
        private int _written;

        public XElement Option(ItemOptionDef option) => new(
            OptionElement,
            option.Key != option.Type ? Field(nameof(ItemOptionDef.Key), option.Key) : null,
            ObjectKeyOf(option.ObjectKey),
            Field(nameof(ItemOptionDef.Type), option.Type),
            Field(nameof(ItemOptionDef.Text), option.Text),
            Field(nameof(ItemOptionDef.Decimals), option.Decimals),
            Field(nameof(ItemOptionDef.RangeMin), Text(option.RangeMin)),
            Field(nameof(ItemOptionDef.RangeMax), Text(option.RangeMax)));

        public XElement Group(OptionGroupEntry group) => new(
            GroupElement,
            Field(nameof(OptionGroupEntry.Key), group.Key),
            ObjectKeyOf(group.ObjectKey),
            group.Group.Entries.Select(entry => new XElement(
                EntryElement,
                new XAttribute(EntryType, entry.Field00),
                new XAttribute(EntryFrom, Text(BitConverter.UInt32BitsToSingle(entry.Field04))),
                new XAttribute(EntryTo, Text(BitConverter.UInt32BitsToSingle(entry.Field08))))).ToList());

        public XElement Set(OptionSetDef set) => new(
            SetElement,
            Field(nameof(OptionSetDef.Key), set.Key),
            ObjectKeyOf(set.ObjectKey),
            set.Abilities.Select(ability => new XElement(
                AbilityElement,
                ObjectKeyOf(ability.ObjectKey),
                Field(nameof(OptionSetAbility.Type), ability.Type),
                Field(nameof(OptionSetAbility.Field09), ability.Field09),
                Field(nameof(OptionSetAbility.Value), Text(ability.Value)))).ToList());

        private XAttribute? ObjectKeyOf(ushort objectKey) =>
            objectKey != _written++ ? new XAttribute(ObjectKeyName, objectKey) : null;
    }

    // Reads the objects in the order the records hold them, counting them.
    private sealed class Reader
    {
        private int _written;

        public ItemOptionDef Option(XElement element)
        {
            var fields = new Fields(element);
            var type = fields.Number<byte>(Name(nameof(ItemOptionDef.Type)));
            var option = new ItemOptionDef(
                Key: fields.OptionalNumber<byte>(Name(nameof(ItemOptionDef.Key))) ?? type,
                ObjectKey: ObjectKeyOf(element, fields),
                Type: type,
                Text: fields.Text(Name(nameof(ItemOptionDef.Text))),
                Decimals: fields.Number<byte>(Name(nameof(ItemOptionDef.Decimals))),
                RangeMin: fields.Single(Name(nameof(ItemOptionDef.RangeMin))),
                RangeMax: fields.Single(Name(nameof(ItemOptionDef.RangeMax))));
            HoldsNothingElse(element, fields);
            return option;
        }

        public OptionGroupEntry Group(XElement element)
        {
            var fields = new Fields(element);
            var group = new OptionGroupEntry(
                Key: fields.Number<uint>(Name(nameof(OptionGroupEntry.Key))),
                ObjectKey: ObjectKeyOf(element, fields),
                Group: new ItemOptionGroupDef([.. Children(element, EntryElement).Select(Entry)]));
            fields.NoOthers();
            return group;
        }

        public OptionSetDef Set(XElement element)
        {
            var fields = new Fields(element);
            var set = new OptionSetDef(
                Key: fields.Number<byte>(Name(nameof(OptionSetDef.Key))),
                ObjectKey: ObjectKeyOf(element, fields),
                Abilities: [.. Children(element, AbilityElement).Select(Ability)]);
            fields.NoOthers();
            return set;
        }

        private static ItemOptionGroupEntry Entry(XElement element)
        {
            var fields = new Fields(element);
            var entry = new ItemOptionGroupEntry(
                fields.Number<byte>(EntryType),
                BitConverter.SingleToUInt32Bits(fields.Single(EntryFrom)),
                BitConverter.SingleToUInt32Bits(fields.Single(EntryTo)));
            HoldsNothingElse(element, fields);
            return entry;
        }

        private OptionSetAbility Ability(XElement element)
        {
            var fields = new Fields(element);
            var ability = new OptionSetAbility(
                ObjectKey: ObjectKeyOf(element, fields),
                Type: fields.Number<byte>(Name(nameof(OptionSetAbility.Type))),
                Field09: fields.Number<byte>(Name(nameof(OptionSetAbility.Field09))),
                Value: fields.Single(Name(nameof(OptionSetAbility.Value))));
            HoldsNothingElse(element, fields);
            return ability;
        }

        private static void HoldsNothingElse(XElement element, Fields fields)
        {
            fields.NoOthers();
            if (Children(element) is [var held, ..])
            {
                throw Refusal(held, $"{element.Name} holds {held.Name}, where it holds nothing");
            }
        }

        private ushort ObjectKeyOf(XElement element, Fields fields)
        {
            var written = _written++;
            return fields.OptionalNumber<ushort>(ObjectKeyName)
                ?? (written <= ushort.MaxValue ? (ushort)written
                    : throw Refusal(element, $"an object after the first {ushort.MaxValue + 1} needs its {ObjectKeyName}"));
        }
    }
}
