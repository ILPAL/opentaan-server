using System.Xml.Linq;
using OpenTaan.Protocol.Data;
using static OpenTaan.GameServer.DataSub.ClientDataXml;

namespace OpenTaan.GameServer.DataSub;

/// <summary>
/// The XML of the client's bingo card table: every field of every record, and how the
/// client's own file wraps them, so that it converts back to that file.
/// </summary>
/// <remarks>
/// The root, <c>BingoCardTable</c>, says how the client's own file wraps the records, as
/// <see cref="ClientDataXml"/> has it. In it, <c>Cards</c> holds a <c>Card</c> for each card,
/// in order, and each holds its <c>Items</c>, its <c>Cells</c> and then its <c>Rewards</c>. A
/// card's <c>key</c> is written only where it differs from its <c>id</c>, and an
/// <c>objectKey</c> only where it differs from the object's place among the objects written,
/// from 0; they are read as those when they are not there.
/// </remarks>
public static class BingoCardTableXml
{
    private const string CardElement = "Card";
    private const string ItemElement = "Item";
    private const string CellElement = "Cell";
    private const string RewardElement = "Reward";

    private const string Explanation =
        " The client's bingo card table, every field of every record, so that it converts back to the client's own file."
        + " A field named by an offset is one whose meaning is not known."
        + " A key and an objectKey are written only where they differ from the card's id and the object's place among the objects written. ";

    private static readonly string ObjectKeyName = Name(nameof(BingoCardDef.ObjectKey));

    /// <summary>The XML of <paramref name="table"/>, whose own file wraps its records as <paramref name="wrapping"/> says.</summary>
    /// <exception cref="ArgumentException">A text holds a character XML cannot.</exception>
    public static byte[] Write(BingoCardTable table, EnvelopeWrapping wrapping)
    {
        ArgumentNullException.ThrowIfNull(table);
        var writer = new Writer();
        return ClientDataXml.Write(Explanation, Root(
            nameof(BingoCardTable),
            wrapping,
            new XElement(nameof(BingoCardTable.Cards), table.Cards.Select(writer.Card).ToList())));
    }

    /// <summary>Reads the table, and how its own file wraps its records.</summary>
    /// <param name="xml">The whole file.</param>
    /// <param name="table">The table, or an empty one when the file is refused.</param>
    /// <param name="wrapping">How the client's own file wraps the records.</param>
    /// <returns>Why the file is refused, or null when it is not.</returns>
    public static string? TryRead(ReadOnlySpan<byte> xml, out BingoCardTable table, out EnvelopeWrapping wrapping)
    {
        BingoCardTable read = new([]);
        var problem = ClientDataXml.TryRead(xml, nameof(BingoCardTable), root =>
        {
            var reader = new Reader();
            read = new BingoCardTable([.. Children(Sections(root, nameof(BingoCardTable.Cards))[0], CardElement).Select(reader.Card)]);
        }, out wrapping);
        table = read;
        return problem;
    }

    private static XAttribute Field(string member, object value) => new(Name(member), value);

    // Writes the objects in the order the records hold them, counting them.
    private sealed class Writer
    {
        private int _written;

        public XElement Card(BingoCardDef card) => new(
            CardElement,
            card.Key != card.Id ? Field(nameof(BingoCardDef.Key), card.Key) : null,
            ObjectKeyOf(card.ObjectKey),
            Field(nameof(BingoCardDef.Id), card.Id),
            Field(nameof(BingoCardDef.Title), card.Title),
            Field(nameof(BingoCardDef.Field10), card.Field10),
            Field(nameof(BingoCardDef.GridSize), card.GridSize),
            Field(nameof(BingoCardDef.RequiredLines), card.RequiredLines),
            Field(nameof(BingoCardDef.Texture), card.Texture),
            Field(nameof(BingoCardDef.Field18), card.Field18),
            new XElement(nameof(BingoCardDef.Items), card.Items.Select(Item).ToList()),
            new XElement(nameof(BingoCardDef.Cells), card.Cells.Select(Cell).ToList()),
            new XElement(nameof(BingoCardDef.Rewards), card.Rewards.Select(Reward).ToList()));

        private XElement Item(BingoItemDef item) => new(
            ItemElement,
            ObjectKeyOf(item.ObjectKey),
            Field(nameof(BingoItemDef.Id), item.Id),
            Field(nameof(BingoItemDef.ItemId), item.ItemId),
            Field(nameof(BingoItemDef.Quantity), item.Quantity),
            Field(nameof(BingoItemDef.Text), item.Text));

        private XElement Cell(BingoCellDef cell) => new(
            CellElement,
            ObjectKeyOf(cell.ObjectKey),
            Field(nameof(BingoCellDef.Position), cell.Position),
            Field(nameof(BingoCellDef.Kind), cell.Kind),
            Field(nameof(BingoCellDef.ObjectiveId), cell.ObjectiveId),
            Field(nameof(BingoCellDef.MaterialItemId), cell.MaterialItemId),
            Field(nameof(BingoCellDef.Required), cell.Required));

        private XElement Reward(BingoRewardDef reward) => new(
            RewardElement,
            ObjectKeyOf(reward.ObjectKey),
            Field(nameof(BingoRewardDef.Kind), reward.Kind),
            Field(nameof(BingoRewardDef.ItemIdOrAmount), reward.ItemIdOrAmount),
            Field(nameof(BingoRewardDef.Weight), reward.Weight),
            Field(nameof(BingoRewardDef.Quantity), reward.Quantity),
            Field(nameof(BingoRewardDef.Variant1), reward.Variant1),
            Field(nameof(BingoRewardDef.Variant2), reward.Variant2),
            Field(nameof(BingoRewardDef.Variant3), reward.Variant3),
            Field(nameof(BingoRewardDef.Days), reward.Days),
            Field(nameof(BingoRewardDef.Expires), $"0x{reward.Expires:X8}"));

        private XAttribute? ObjectKeyOf(ushort objectKey) =>
            objectKey != _written++ ? new XAttribute(ObjectKeyName, objectKey) : null;
    }

    // Reads the objects in the order the records hold them, counting them.
    private sealed class Reader
    {
        private int _written;

        public BingoCardDef Card(XElement element)
        {
            var fields = new Fields(element);
            var id = fields.Number<uint>(Name(nameof(BingoCardDef.Id)));
            var objectKey = ObjectKeyOf(element, fields);
            var sections = Sections(element, nameof(BingoCardDef.Items), nameof(BingoCardDef.Cells), nameof(BingoCardDef.Rewards));
            var card = new BingoCardDef(
                Key: fields.OptionalNumber<uint>(Name(nameof(BingoCardDef.Key))) ?? id,
                ObjectKey: objectKey,
                Id: id,
                Title: fields.Text(Name(nameof(BingoCardDef.Title))),
                Field10: fields.Number<byte>(Name(nameof(BingoCardDef.Field10))),
                GridSize: fields.Number<byte>(Name(nameof(BingoCardDef.GridSize))),
                RequiredLines: fields.Number<byte>(Name(nameof(BingoCardDef.RequiredLines))),
                Texture: fields.Text(Name(nameof(BingoCardDef.Texture))),
                Field18: fields.Number<byte>(Name(nameof(BingoCardDef.Field18))),
                Items: [.. Children(sections[0], ItemElement).Select(Item)],
                Cells: [.. Children(sections[1], CellElement).Select(Cell)],
                Rewards: [.. Children(sections[2], RewardElement).Select(Reward)]);
            fields.NoOthers();
            return card;
        }

        private BingoItemDef Item(XElement element)
        {
            var fields = new Fields(element);
            var item = new BingoItemDef(
                ObjectKey: ObjectKeyOf(element, fields),
                Id: fields.Number<uint>(Name(nameof(BingoItemDef.Id))),
                ItemId: fields.Number<uint>(Name(nameof(BingoItemDef.ItemId))),
                Quantity: fields.Number<ushort>(Name(nameof(BingoItemDef.Quantity))),
                Text: fields.Text(Name(nameof(BingoItemDef.Text))));
            HoldsNothingElse(element, fields);
            return item;
        }

        private BingoCellDef Cell(XElement element)
        {
            var fields = new Fields(element);
            var cell = new BingoCellDef(
                ObjectKey: ObjectKeyOf(element, fields),
                Position: fields.Number<byte>(Name(nameof(BingoCellDef.Position))),
                Kind: fields.Number<byte>(Name(nameof(BingoCellDef.Kind))),
                ObjectiveId: fields.Number<uint>(Name(nameof(BingoCellDef.ObjectiveId))),
                MaterialItemId: fields.Number<uint>(Name(nameof(BingoCellDef.MaterialItemId))),
                Required: fields.Number<byte>(Name(nameof(BingoCellDef.Required))));
            HoldsNothingElse(element, fields);
            return cell;
        }

        private BingoRewardDef Reward(XElement element)
        {
            var fields = new Fields(element);
            var reward = new BingoRewardDef(
                ObjectKey: ObjectKeyOf(element, fields),
                Kind: fields.Number<byte>(Name(nameof(BingoRewardDef.Kind))),
                ItemIdOrAmount: fields.Number<uint>(Name(nameof(BingoRewardDef.ItemIdOrAmount))),
                Weight: fields.Number<uint>(Name(nameof(BingoRewardDef.Weight))),
                Quantity: fields.Number<uint>(Name(nameof(BingoRewardDef.Quantity))),
                Variant1: fields.Number<uint>(Name(nameof(BingoRewardDef.Variant1))),
                Variant2: fields.Number<uint>(Name(nameof(BingoRewardDef.Variant2))),
                Variant3: fields.Number<uint>(Name(nameof(BingoRewardDef.Variant3))),
                Days: fields.Number<ushort>(Name(nameof(BingoRewardDef.Days))),
                Expires: fields.Number<uint>(Name(nameof(BingoRewardDef.Expires))));
            HoldsNothingElse(element, fields);
            return reward;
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
