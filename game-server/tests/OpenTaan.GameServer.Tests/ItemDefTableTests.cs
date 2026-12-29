using System.Text;
using OpenTaan.GameServer.DataSub;
using OpenTaan.Protocol.Data;

namespace OpenTaan.Tests.GameServer;

/// <summary>
/// The client's item table in each of its forms: its records, the client's own file of them,
/// their XML and the JSON of what the server uses of its items. Every record is invented.
/// </summary>
public sealed class ItemDefTableTests
{
    // The client's item classes and the two classes items hold, by the checksum of their names.
    private const uint ItemDefClass = 0x0A60029E;
    private const uint PartClass = 0x18930435;
    private const uint CostumeClass = 0x27CE057E;
    private const uint PartnerClass = 0x27B8057A;
    private const uint CostumeDataClass = 0x2EF405E9;
    private const uint OptionGroupClass = 0x43A70724;

    private const string Open = """<ItemDefTable compressed="true" scrambleKey="0"><Items>""";
    private const string Close = "</Items></ItemDefTable>";
    private const string ItemFields = """name="" field10="0" type="12" field14="0" field18="0" field1C="1" field1E="0" field1F="0" field20="" field30="" soulPoints="0" field28="0" field2C="" """;
    private const string PartFields = """field44="0" field46="0" field48="0" field4A="0" """;
    private const string CostumeFields = """field08="0" field0C="" field10="" field14="" field18="" """;

    private static readonly EnvelopeWrapping Wrapping = new(Compressed: true, ScrambleKey: 0x0BADF00D);

    // The cap's tree: the bonuses it gives, and a node with text.
    private static readonly DataNode Bonus = new("option", string.Empty, [], [
        new DataNode("bonus", string.Empty, [], [new DataNode("alive", string.Empty, [new NamedValue("exp", "0.072"), new NamedValue("gold", "0.5")], [])]),
        new DataNode("name", "head_a", [], []),
    ]);

    // An item of the class the others extend, with no option group and no tree.
    private static readonly byte[] RenameCard =
    [
        .. Encoded.UInt32(590_001), .. New(ItemDefClass, 0),
        .. FieldsOf(590_001, "Rename card", type: 40, field20: "rename", field30: "Renames a character"), .. Encoded.UInt32(0), 0,
    ];

    // A worn item up to the flag before its tree: one option group of two entries.
    private static readonly byte[] CapToTree =
    [
        .. Encoded.UInt32(510_001), .. New(PartClass, 1), .. FieldsOf(510_001, "Red cap", type: 12, field10: 1, field20: "redcap"),
        .. Encoded.UInt32(1), .. New(OptionGroupClass, 2),
        .. Encoded.UInt32(2), 9, .. Encoded.UInt32(0x40A00000), .. Encoded.UInt32(0x41400000), 10, .. Encoded.UInt32(0x40400000), .. Encoded.UInt32(0xC1200000),
    ];

    // Where the flag before the cap's tree ends.
    private static readonly int TreeFlagEnd = sizeof(uint) + RenameCard.Length + CapToTree.Length + 1;

    private static readonly byte[] OneOfEach = Records();

    public static TheoryData<DataNode, string> TreesPlainXmlCannotHold => new()
    {
        { new DataNode(string.Empty, string.Empty, [], []), "the tag \"\" is no XML name" },
        { new DataNode("a", string.Empty, [], [new DataNode("b c", string.Empty, [], [])]), "the tag \"b c\" is no XML name" },
        { new DataNode("a", string.Empty, [new NamedValue("xmlns", "urn:x")], []), "its node a has an attribute named \"xmlns\", which is no XML name for one" },
        { new DataNode("a", string.Empty, [new NamedValue("1x", "1")], []), "its node a has an attribute named \"1x\", which is no XML name for one" },
        { new DataNode("a", string.Empty, [new NamedValue("x", "1"), new NamedValue("x", "2")], []), "its node a has two attributes named x" },
        { new DataNode("a", "text", [], [new DataNode("b", string.Empty, [], [])]), "its node a has both text and children" },
        { new DataNode("a", "  ", [], []), "the text of its node a is only white space, which XML does not keep" },
        { new DataNode("a", "line\rbreak", [], []), "the text of its node a holds a carriage return, which XML text does not keep" },
    };

    [Fact]
    public void TheRecordsAreOneMapOfItemsOfFourClassesFieldByFieldAsTheClientReadsThem()
    {
        Assert.Null(ItemDefTable.TryRead(OneOfEach, out var table));

        Assert.Equal([590_001u, 510_001u, 530_001u, 540_001u], table.Items.Select(entry => entry.Key));
        Assert.Equal([0, 1, 3, 5], table.Items.Select(entry => (int)entry.ObjectKey));

        var card = Assert.IsType<ItemDef>(table.Items[0].Item);
        Assert.Equal(
            (590_001u, "Rename card", (byte)0, (ushort)40, (ushort)1, "rename", "Renames a character", 0u, ""),
            (card.Id, card.Name, card.Field10, card.Type, card.Field1C, card.Field20, card.Field30, card.SoulPoints, card.Field2C));
        Assert.Empty(card.OptionGroups);
        Assert.Null(card.Tree);

        var cap = Assert.IsType<ItemDefPart>(table.Items[1].Item);
        Assert.Equal(((byte)1, (ushort)12), (cap.Field10, cap.Type));
        Assert.Equal(((byte)1, (ushort)411, (ushort)0, (ushort)0), (cap.Field44, cap.Field46, cap.Field48, cap.Field4A));
        var group = Assert.Single(cap.OptionGroups);
        ItemOptionGroupEntry[] entries = [new(9, 0x40A00000, 0x41400000), new(10, 0x40400000, 0xC1200000)];
        Assert.Equal(2, group.ObjectKey);
        Assert.Equal(entries, group.Written!.Entries);
        Assert.Equal(0, cap.Tree!.TreeKey);
        Assert.Equal(Bonus.ToBytes(), cap.Tree.Written!.ToBytes());

        var costume = Assert.IsType<ItemDefCostume>(table.Items[2].Item);
        Assert.Equal(new ObjectPlace<ItemOptionGroupDef>(2, null), Assert.Single(costume.OptionGroups));
        Assert.Equal(new TreePlace(0, null), costume.Tree);
        Assert.Equal(new ObjectPlace<ItemCostumeData>(4, new ItemCostumeData(11, "head_a", "skin_a", string.Empty, string.Empty)), Assert.Single(costume.Costumes));

        var partner = Assert.IsType<ItemDefPartner>(table.Items[3].Item);
        Assert.Equal((ushort)26, partner.Type);
        Assert.Empty(partner.OptionGroups);
        Assert.Null(partner.Tree);
        Assert.Equal(new ObjectPlace<ItemCostumeData>(4, null), Assert.Single(partner.Costumes));

        Assert.Equal(OneOfEach, table.ToRecords());
    }

    [Fact]
    public void ATableWithEveryFormOfPlaceReadsBackFromItsRecordsToTheSameRecords()
    {
        var records = Varied().ToRecords();

        Assert.Null(ItemDefTable.TryRead(records, out var table));

        Assert.Equal(records, table.ToRecords());
    }

    [Fact]
    public void ATableWithNoItemsIsATable()
    {
        Assert.Null(ItemDefTable.TryRead(Encoded.UInt32(0), out var table));

        Assert.Empty(table.Items);
    }

    [Fact]
    public void TheRecordsOfTheOtherTablesAreRefusedNamingThemAndTheirTablesRefuseItemsNamingTheItemTable()
    {
        byte[] drops = [.. Encoded.UInt32(1), .. Encoded.UInt16(2561), .. New(0x18340418, 0), .. new byte[22], .. Encoded.UInt32(0)];
        byte[] shop = [.. Encoded.UInt32(1), .. Encoded.UInt32(101), .. New(0x0DF50313, 0)];

        Assert.Equal("it holds the client's item drop table, not the client's item table", ItemDefTable.TryRead(drops, out var table));
        Assert.Equal("it holds the client's shop table, not the client's item table", ItemDefTable.TryRead(shop, out _));
        Assert.Equal("it holds the client's item table, not the client's shop table", ShopTable.TryRead(OneOfEach, out _));
        Assert.Equal("it holds the client's item table, not the client's item drop table", ItemDropTable.TryRead(OneOfEach, out _));
        Assert.Empty(table.Items);
    }

    [Fact]
    public void RecordsOfNoTableTheServerReadsAreRefusedSayingSo()
    {
        byte[] records = [.. Encoded.UInt32(1), .. Encoded.UInt32(7), .. New(CostumeDataClass, 0)];

        Assert.Equal(
            "it does not hold the client's item table, nor another table this server reads: its first record starts none of them",
            ItemDefTable.TryRead(records, out _));
    }

    [Fact]
    public void AnEntryThatNamesAnItemWrittenBeforeOrIsOfAnotherClassIsRefused()
    {
        byte[] before = [.. Encoded.UInt32(2), .. RenameCard, .. Encoded.UInt32(7), .. Before(0), .. new byte[64]];
        byte[] otherClass = [.. Encoded.UInt32(2), .. RenameCard, .. Encoded.UInt32(7), .. New(CostumeDataClass, 1), .. new byte[64]];

        Assert.Contains(
            $"the record before byte {sizeof(uint) + RenameCard.Length + sizeof(uint) + sizeof(ushort)} names an object read before it, where the table holds only a new one",
            ItemDefTable.TryRead(before, out _),
            StringComparison.Ordinal);
        Assert.Contains(
            $"the record before byte {sizeof(uint) + RenameCard.Length + sizeof(uint) + sizeof(ushort) + sizeof(uint)} is of a class the table does not hold there",
            ItemDefTable.TryRead(otherClass, out _),
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData((ushort)9, (ushort)4, "a place for an option group names the key 9, which no object before it has")]
    [InlineData((ushort)1, (ushort)4, "a place for an option group names the key 1, which an object of another class has")]
    [InlineData((ushort)2, (ushort)2, "two objects have the key 2")]
    public void APlaceThatNamesNoObjectBeforeItOrOneOfAnotherClassOrAKeyTakenIsRefused(ushort optionGroupRef, ushort costumeKey, string expected)
    {
        var records = Records(optionGroupRef: optionGroupRef, costumeKey: costumeKey);

        Assert.Equal($"its records cannot be read as the client's item table: {expected}", ItemDefTable.TryRead(records, out var table));
        Assert.Empty(table.Items);
    }

    [Fact]
    public void ATreeFlagOtherThan0Or1OrATreeThatDoesNotStartAsOneOrNamesNoTreeBeforeItIsRefused()
    {
        Assert.Equal(
            $"its records cannot be read as the client's item table: the flag that ends at byte {TreeFlagEnd}, which says whether a tree follows it, is 2, not 0 or 1",
            ItemDefTable.TryRead(Records(treeFlag: 2), out _));
        Assert.Equal(
            $"its records cannot be read as the client's item table: the tree before byte {TreeFlagEnd + sizeof(ushort)} does not start as a tree does",
            ItemDefTable.TryRead(Records(treeMarker: 0x47AA), out _));
        Assert.Equal(
            "its records cannot be read as the client's item table: a place for a tree names the key 5, which no tree before it has",
            ItemDefTable.TryRead(Records(treeRef: 5), out _));
    }

    [Fact]
    public void ATreeNestedDeeperThanTreesMayIsRefusedAndOneAsDeepIsNot()
    {
        var start = sizeof(uint) + sizeof(uint) + 8 + FieldsOf(7, string.Empty, type: 12).Length + sizeof(uint) + 1 + sizeof(ushort) + sizeof(ushort);

        Assert.Null(ItemDefTable.TryRead(WithTree(NestedTree(DataNode.MaximumDepth)), out _));
        Assert.Equal(
            $"its records cannot be read as the client's item table: the tree that starts at byte {start} nests more than {DataNode.MaximumDepth} deep",
            ItemDefTable.TryRead(WithTree(NestedTree(DataNode.MaximumDepth + 1)), out _));
        Assert.Contains(
            $"nests more than {DataNode.MaximumDepth} deep",
            ItemDefTable.TryRead(WithTree(NestedTree(50_000)), out _),
            StringComparison.Ordinal);
    }

    [Fact]
    public void RecordsThatEndEarlyOrHaveBytesAfterTheLastOrACountTheRestCouldNotHoldAreRefused()
    {
        byte[] counted = [.. OneOfEach];
        Encoded.UInt32(0x10000000).CopyTo(counted, 0);

        // Cut before the count of the partner's pieces of costume, the last count, and in it.
        var countAt = OneOfEach.Length - sizeof(uint) - 4;
        Assert.Contains($"the field at byte {countAt} runs past their end", ItemDefTable.TryRead(OneOfEach.AsSpan(0, countAt), out _), StringComparison.Ordinal);
        Assert.Contains(
            $"the count or length that ends at byte {countAt + sizeof(uint)} is larger than the rest of them could hold",
            ItemDefTable.TryRead(OneOfEach.AsSpan(0, OneOfEach.Length - 1), out _),
            StringComparison.Ordinal);
        Assert.Contains($"bytes follow their last record, from byte {OneOfEach.Length}", ItemDefTable.TryRead([.. OneOfEach, 0], out _), StringComparison.Ordinal);
        Assert.Contains("the count or length that ends at byte 4 is larger than the rest of them could hold", ItemDefTable.TryRead(counted, out _), StringComparison.Ordinal);
    }

    [Fact]
    public void AnOptionGroupThatCountsMoreEntriesThanTheRestCouldHoldIsRefused()
    {
        // The cap's count of entries, one more than the bytes after it could hold, though
        // fewer than those bytes.
        var countAt = sizeof(uint) + RenameCard.Length + CapToTree.Length - (2 * 9) - sizeof(uint);
        byte[] records = [.. OneOfEach];
        Encoded.UInt32((uint)(((records.Length - countAt - sizeof(uint)) / 9) + 1)).CopyTo(records, countAt);

        Assert.Equal(
            $"its records cannot be read as the client's item table: the count or length that ends at byte {countAt + sizeof(uint)} is larger than the rest of them could hold",
            ItemDefTable.TryRead(records, out _));
    }

    [Fact]
    public void ATextThatIsNotValidUtf16IsRefused()
    {
        // A high surrogate with no low one after it, in place of the first letter of the card's name.
        byte[] records = [.. OneOfEach];
        Encoded.UInt16(0xD800).CopyTo(records, 24);

        Assert.Contains("the text that ends at byte 46 is not valid UTF-16", ItemDefTable.TryRead(records, out _), StringComparison.Ordinal);
    }

    [Fact]
    public void ATableIsMadeOnlyOfEntriesAndPlacesTheClientsTablesHold()
    {
        var tree = new TreePlace(0, Bonus);
        var deep = new TreePlace(0, NestedNode(DataNode.MaximumDepth + 1));

        Assert.Contains("two entries have the key 7", Refusal([new(7, 0, Item(7)), new(7, 1, Item(8))]), StringComparison.Ordinal);
        Assert.Contains("two objects have the key 0", Refusal([new(7, 0, Item(7)), new(8, 0, Item(8))]), StringComparison.Ordinal);
        Assert.Contains("two trees have the key 0", Refusal([new(7, 0, Item(7, tree: tree)), new(8, 1, Item(8, tree: tree))]), StringComparison.Ordinal);
        Assert.Contains($"a tree nests more than {DataNode.MaximumDepth} deep", Refusal([new(7, 0, Item(7, tree: deep))]), StringComparison.Ordinal);
        Assert.Contains(
            "the item 7 is of a class the client's table holds no item of",
            Refusal([new(7, 0, new OtherItem(Item(7)))]),
            StringComparison.Ordinal);

        static string Refusal(ItemEntry[] items) => Assert.Throws<ArgumentException>(() => new ItemDefTable(items)).Message;
    }

    [Fact]
    public void TheServerFilesEachItemUnderTheKeyTheClientFindsItByWithItsTypeAndCategoryInTheOrderOfTheKeys()
    {
        const string Expected = """
            {
              "items": [
                {
                  "itemId": 7,
                  "type": 40,
                  "category": 0
                },
                {
                  "itemId": 530001,
                  "type": 22,
                  "optionGroups": [
                    []
                  ],
                  "category": 0
                },
                {
                  "itemId": 540001,
                  "type": 26,
                  "optionGroups": [
                    [
                      {
                        "type": 255,
                        "from": -3.4028235E+38,
                        "to": 0
                      }
                    ]
                  ],
                  "category": 0
                },
                {
                  "itemId": 600000,
                  "type": 12,
                  "optionGroups": [
                    [
                      {
                        "type": 255,
                        "from": -3.4028235E+38,
                        "to": 0
                      }
                    ],
                    []
                  ],
                  "category": 255
                }
              ]
            }
            """;

        var items = Varied().ToDefinitions();

        Assert.Equal(new ItemDefinition(7, ItemType.Rename, Category: 0), items[0]);
        Assert.Equal(Expected, Encoding.UTF8.GetString(ItemDefTableJson.Write(items)));
    }

    [Fact]
    public void TheClientsOwnFileOfTheTableTakesItsRecordsOutAsTheyWent()
    {
        var file = OriginalFile.Write(OneOfEach, Wrapping);

        Assert.Equal(ClientDataFormat.Original, ClientDataFile.FormatOf(file));
        Assert.Null(OriginalFile.TryRead(file, out var records, out var wrapping));
        Assert.Equal(OneOfEach, records);
        Assert.Equal(Wrapping, wrapping);
    }

    [Fact]
    public void TheXmlConvertsBackToTheSameRecordsAndTheSameWrapping()
    {
        var xml = ItemDefTableXml.Write(Varied(), Wrapping);

        Assert.Equal(ClientDataFormat.Xml, ClientDataFile.FormatOf(xml));
        Assert.Null(ItemDefTableXml.TryRead(xml, out var table, out var wrapping));
        Assert.Equal(Varied().ToRecords(), table.ToRecords());
        Assert.Equal(Wrapping, wrapping);
    }

    [Fact]
    public void TheXmlNamesEachItemByItsClassAndWritesItsTreeAsPlainXml()
    {
        string[] expected =
        [
            """<?xml version="1.0" encoding="utf-8"?>""",
            """<ItemDefTable compressed="true" scrambleKey="0x0BADF00D">""",
            """  <Items>""",
            """    <ItemDef id="590001" name="Rename card" field10="0" type="40" field14="0" field18="0" field1C="1" field1E="0" field1F="0" field20="rename" field30="Renames a character" soulPoints="0" field28="0" field2C="" />""",
            """    <ItemDefPart id="510001" name="Red cap" field10="1" type="12" field14="0" field18="0" field1C="1" field1E="0" field1F="0" field20="redcap" field30="" soulPoints="0" field28="0" field2C="" field44="1" field46="411" field48="0" field4A="0">""",
            """      <OptionGroup objectKey="2">""",
            """        <Entry field00="9" field04="1084227584" field08="1094713344" />""",
            """        <Entry field00="10" field04="1077936128" field08="3240099840" />""",
            """      </OptionGroup>""",
            """      <Tree treeKey="0">""",
            """        <option>""",
            """          <bonus>""",
            """            <alive exp="0.072" gold="0.5" />""",
            """          </bonus>""",
            """          <name>head_a</name>""",
            """        </option>""",
            """      </Tree>""",
            """    </ItemDefPart>""",
            """    <ItemDefCostume id="530001" name="Idol" field10="4" type="22" field14="0" field18="0" field1C="1" field1E="0" field1F="0" field20="" field30="" soulPoints="0" field28="0" field2C="" field44="0" field46="0" field48="0" field4A="0">""",
            """      <OptionGroupRef objectKey="2" />""",
            """      <TreeRef treeKey="0" />""",
            """      <Costume objectKey="4" field08="11" field0C="head_a" field10="skin_a" field14="" field18="" />""",
            """    </ItemDefCostume>""",
            """    <ItemDefPartner id="540001" name="Partner" field10="4" type="26" field14="0" field18="0" field1C="1" field1E="0" field1F="0" field20="" field30="" soulPoints="0" field28="0" field2C="" field44="0" field46="0" field48="0" field4A="0">""",
            """      <CostumeRef objectKey="4" />""",
            """    </ItemDefPartner>""",
            """  </Items>""",
            """</ItemDefTable>""",
        ];
        Assert.Null(ItemDefTable.TryRead(OneOfEach, out var table));

        var lines = Encoding.UTF8.GetString(ItemDefTableXml.Write(table, Wrapping)).Split('\n');

        string[] withoutTheComment = [lines[0], .. lines[2..]];
        Assert.StartsWith("<!--", lines[1], StringComparison.Ordinal);
        Assert.Equal(expected, withoutTheComment);
    }

    [Fact]
    public void TheXmlWritesKeysTheClientsTableWouldNotGiveAndTheKeysReferencesName()
    {
        var xml = Encoding.UTF8.GetString(ItemDefTableXml.Write(Varied(), Wrapping));

        Assert.Contains("""<ItemDef key="7" objectKey="5" id="590001" name="line&#xD;&#xA;break&#x9;tab &amp; &lt;&quot;quotes&quot;&gt; Rừng" """, xml, StringComparison.Ordinal);
        Assert.Contains("""<ItemDefPart key="600000" id="510001" """, xml, StringComparison.Ordinal);
        Assert.Contains("""<OptionGroup objectKey="2">""", xml, StringComparison.Ordinal);
        Assert.Contains("""<OptionGroup objectKey="3" />""", xml, StringComparison.Ordinal);
        Assert.Contains("""<Tree treeKey="3">""", xml, StringComparison.Ordinal);
        Assert.Contains("""<name> head""" + "\n" + """	a &amp; &lt;b&gt; </name>""", xml, StringComparison.Ordinal);
        Assert.Contains("""<ItemDefCostume id="530001" """, xml, StringComparison.Ordinal);
        Assert.Contains("""<Costume objectKey="9" """, xml, StringComparison.Ordinal);
        Assert.Contains("""<Costume objectKey="6" """, xml, StringComparison.Ordinal);
        Assert.Contains("""<ItemDefPartner id="540001" """, xml, StringComparison.Ordinal);
        Assert.Contains("""<OptionGroupRef objectKey="2" />""", xml, StringComparison.Ordinal);
        Assert.Contains("""      <Tree>""", xml, StringComparison.Ordinal);
        Assert.Contains("""<CostumeRef objectKey="9" />""", xml, StringComparison.Ordinal);
    }

    [Fact]
    public void AnXmlNumberMayBeHexadecimalAndAKeyNotWrittenIsTheOneItsPlaceGives()
    {
        const string Xml = """
            <ItemDefTable compressed="false" scrambleKey="0">
              <Items>
                <ItemDef id="0x900B1" name="Rename card" field10="0" type="0x28" field14="0" field18="0" field1C="1" field1E="0" field1F="0" field20="rename" field30="Renames a character" soulPoints="0" field28="0" field2C="" />
                <ItemDefPart id="510001" name="Red cap" field10="1" type="12" field14="0" field18="0" field1C="1" field1E="0" field1F="0" field20="redcap" field30="" soulPoints="0" field28="0" field2C="" field44="1" field46="411" field48="0" field4A="0">
                  <OptionGroup>
                    <Entry field00="9" field04="0x40A00000" field08="0x41400000" />
                    <Entry field00="10" field04="0x40400000" field08="0xC1200000" />
                  </OptionGroup>
                  <Tree><option><bonus><alive exp="0.072" gold="0.5" /></bonus><name>head_a</name></option></Tree>
                </ItemDefPart>
                <ItemDefCostume id="530001" name="Idol" field10="4" type="22" field14="0" field18="0" field1C="1" field1E="0" field1F="0" field20="" field30="" soulPoints="0" field28="0" field2C="" field44="0" field46="0" field48="0" field4A="0">
                  <OptionGroupRef objectKey="2" />
                  <TreeRef treeKey="0" />
                  <Costume field08="11" field0C="head_a" field10="skin_a" field14="" field18="" />
                </ItemDefCostume>
                <ItemDefPartner id="540001" name="Partner" field10="4" type="26" field14="0" field18="0" field1C="1" field1E="0" field1F="0" field20="" field30="" soulPoints="0" field28="0" field2C="" field44="0" field46="0" field48="0" field4A="0">
                  <CostumeRef objectKey="4" />
                </ItemDefPartner>
              </Items>
            </ItemDefTable>
            """;

        Assert.Null(ItemDefTableXml.TryRead(Encoding.UTF8.GetBytes(Xml), out var table, out var wrapping));

        Assert.Equal(OneOfEach, table.ToRecords());
        Assert.Equal(new EnvelopeWrapping(Compressed: false, ScrambleKey: 0), wrapping);
    }

    [Theory]
    [InlineData("""<Table compressed="true" scrambleKey="0"><Items /></Table>""", "line 1: the root is Table, not ItemDefTable")]
    [InlineData("""<ItemDefTable compressed="true" scrambleKey="0"><Drops /></ItemDefTable>""", "ItemDefTable holds Items, and nothing else")]
    [InlineData($"""{Open}<Item id="7" />{Close}""", "Items holds Item, where it holds only ItemDef or ItemDefPart or ItemDefCostume or ItemDefPartner")]
    [InlineData($"""{Open}<ItemDef id="7" {ItemFields}><Costume {CostumeFields}/></ItemDef>{Close}""", "ItemDef holds Costume, where it holds only OptionGroup or OptionGroupRef or Tree or TreeRef")]
    [InlineData($"""{Open}<ItemDefPart id="7" {ItemFields}{PartFields}><Tree><a /></Tree><OptionGroup /></ItemDefPart>{Close}""", "ItemDefPart holds its option groups, then its tree, then the pieces of its costume, in that order")]
    [InlineData($"""{Open}<ItemDef id="7" {ItemFields}><Tree><a /></Tree><TreeRef treeKey="0" /></ItemDef>{Close}""", "ItemDef holds one Tree or TreeRef at most")]
    [InlineData($"""{Open}<ItemDef id="7" {ItemFields}><Tree /></ItemDef>{Close}""", "Tree holds one element, the root of the tree")]
    [InlineData($"""{Open}<ItemDef id="7" {ItemFields}><Tree><a /><b /></Tree></ItemDef>{Close}""", "Tree holds one element, the root of the tree")]
    [InlineData($"""{Open}<ItemDef id="7" {ItemFields}><Tree treeKey="0" field00="1"><a /></Tree></ItemDef>{Close}""", "Tree has field00, which it does not take")]
    [InlineData($"""{Open}<ItemDef id="7" {ItemFields}><Tree>a</Tree></ItemDef>{Close}""", "Tree holds text, where it holds only elements")]
    [InlineData($"""{Open}<ItemDef id="7" {ItemFields}><Tree><a>text<b /></a></Tree></ItemDef>{Close}""", "a holds both text and nodes, where a node of a tree holds either")]
    [InlineData($"""{Open}<ItemDef id="7" {ItemFields}><Tree><a xmlns="urn:x" /></Tree></ItemDef>{Close}""", "is in a namespace, where no node of a tree is")]
    [InlineData($"""{Open}<ItemDef id="7" {ItemFields}><Tree><a xmlns:p="urn:x" p:b="1" /></Tree></ItemDef>{Close}""", "which is of a namespace, where no node of a tree has one")]
    [InlineData($"""{Open}<ItemDef id="7" {ItemFields}><OptionGroup /><OptionGroupRef objectKey="1" field00="1" /></ItemDef>{Close}""", "OptionGroupRef has field00, which it does not take")]
    [InlineData($"""{Open}<ItemDef id="7" {ItemFields}><OptionGroupRef /></ItemDef>{Close}""", "OptionGroupRef has no objectKey")]
    [InlineData($"""{Open}<ItemDefCostume id="7" {ItemFields}{PartFields}><Costume {CostumeFields}/><CostumeRef objectKey="1"><Costume {CostumeFields}/></CostumeRef></ItemDefCostume>{Close}""", "CostumeRef holds Costume, where it holds nothing")]
    [InlineData($"""{Open}<ItemDefCostume id="7" {ItemFields}{PartFields}><Costume {CostumeFields}><Costume {CostumeFields}/></Costume></ItemDefCostume>{Close}""", "Costume holds Costume, where it holds nothing")]
    [InlineData($"""{Open}<ItemDefCostume id="7" {ItemFields}{PartFields}><Costume field08="0" /></ItemDefCostume>{Close}""", "Costume has no field0C")]
    [InlineData($"""{Open}<ItemDef id="7" {ItemFields}><OptionGroup><Entry field00="1" field04="0" field08="0"><Entry /></Entry></OptionGroup></ItemDef>{Close}""", "Entry holds Entry, where it holds nothing")]
    [InlineData($"""{Open}<ItemDef id="7" {ItemFields}><OptionGroup><Costume {CostumeFields}/></OptionGroup></ItemDef>{Close}""", "OptionGroup holds Costume, where it holds only Entry")]
    [InlineData($"""{Open}<ItemDefPart id="7" {ItemFields}/>{Close}""", "ItemDefPart has no field44")]
    [InlineData($"""{Open}<ItemDef id="7" {ItemFields}field44="0" />{Close}""", "ItemDef has field44, which it does not take")]
    [InlineData($"""{Open}<ItemDef id="7" name="" field10="0" type="65536" field14="0" field18="0" field1C="1" field1E="0" field1F="0" field20="" field30="" soulPoints="0" field28="0" field2C="" />{Close}""", "type is 65536, which is no number its field holds")]
    [InlineData($"""{Open}<ItemDef id="7" {ItemFields}><OptionGroupRef objectKey="9" /></ItemDef>{Close}""", "a place for an option group names the key 9, which no object before it has")]
    [InlineData($"""{Open}<ItemDef id="7" {ItemFields}><OptionGroupRef objectKey="0" /></ItemDef>{Close}""", "a place for an option group names the key 0, which an object of another class has")]
    [InlineData($"""{Open}<ItemDef id="7" {ItemFields}><TreeRef treeKey="3" /></ItemDef>{Close}""", "a place for a tree names the key 3, which no tree before it has")]
    [InlineData($"""{Open}<ItemDef id="7" {ItemFields}/><ItemDef id="7" {ItemFields}/>{Close}""", "two entries have the key 7")]
    [InlineData($"""{Open}<ItemDef id="7" {ItemFields}/><ItemDef objectKey="0" id="8" {ItemFields}/>{Close}""", "two objects have the key 0")]
    public void XmlThatIsNotTheTableIsRefusedSayingWhy(string xml, string expected)
    {
        var problem = ItemDefTableXml.TryRead(Encoding.UTF8.GetBytes(xml), out var table, out _);

        Assert.Contains(expected, problem, StringComparison.Ordinal);
        Assert.Empty(table.Items);
    }

    [Fact]
    public void XmlOfATreeNestedDeeperThanTreesMayIsRefusedAndOfOneAsDeepIsNot()
    {
        Assert.Null(ItemDefTableXml.TryRead(NestedTreeXml(DataNode.MaximumDepth), out var table, out _));
        Assert.Null(ItemDefTable.TryRead(table.ToRecords(), out _));

        Assert.Contains(
            $"line 2: a tree nests more than {DataNode.MaximumDepth} deep",
            ItemDefTableXml.TryRead(NestedTreeXml(DataNode.MaximumDepth + 1), out _, out _),
            StringComparison.Ordinal);
        Assert.Contains(
            $"a tree nests more than {DataNode.MaximumDepth} deep",
            ItemDefTableXml.TryRead(NestedTreeXml(20_000), out _, out _),
            StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(TreesPlainXmlCannotHold))]
    public void ATreePlainXmlCannotHoldAsItIsIsNotWrittenAsXml(DataNode tree, string expected)
    {
        var table = new ItemDefTable([new ItemEntry(7, 0, Item(7, tree: new TreePlace(0, tree)))]);

        var problem = Assert.Throws<ArgumentException>(() => ItemDefTableXml.Write(table, Wrapping));

        Assert.Equal($"The tree of the item 7 is not one plain XML can hold as it is: {expected}.", problem.Message);
    }

    [Fact]
    public void JsonWithANullItemIsRefused()
    {
        Assert.Equal("An item is null.", ItemDefTableJson.TryRead("""{ "items": [ null ] }"""u8, out var items));
        Assert.Empty(items);
    }

    [Fact]
    public void TheSameTableInEveryFormatGivesTheSameItems()
    {
        var table = Varied();
        byte[][] files =
        [
            OriginalFile.Write(table.ToRecords(), Wrapping),
            ItemDefTableXml.Write(table, Wrapping),
            ItemDefTableJson.Write(table.ToDefinitions()),
        ];

        foreach (var file in files)
        {
            Assert.Null(ItemDefTable.TryReadDefinitions(file, out var items));
            Assert.Equal(ItemDefTableJson.Write(table.ToDefinitions()), ItemDefTableJson.Write(items));
        }
    }

    [Theory]
    [InlineData(ClientDataFormat.Original, "cannot be opened")]
    [InlineData(ClientDataFormat.Xml, "line 1: the root is ShopTable, not ItemDefTable")]
    [InlineData(ClientDataFormat.Json, "rows")]
    public void AFileInAFormatThatDoesNotHoldTheTableIsRefusedSayingWhy(ClientDataFormat format, string expected)
    {
        var file = format switch
        {
            ClientDataFormat.Original => Damaged(OriginalFile.Write(OneOfEach, Wrapping)),
            ClientDataFormat.Xml => Encoding.UTF8.GetBytes("""<ShopTable compressed="true" scrambleKey="0"><Stocks /><Rows /></ShopTable>"""),
            _ => Encoding.UTF8.GetBytes("""{ "rows": [] }"""),
        };

        Assert.Contains(expected, ItemDefTable.TryReadDefinitions(file, out var items), StringComparison.Ordinal);
        Assert.Empty(items);

        static byte[] Damaged(byte[] file)
        {
            file[^1] ^= 0xFF;
            return file;
        }
    }

    [Fact]
    public void AFileInNoFormatIsRefused()
    {
        Assert.Equal("it is not the client's own file, nor XML, nor JSON", ItemDefTable.TryReadDefinitions("items"u8, out var items));
        Assert.Empty(items);
    }

    // The records of a rename card; a cap with an option group and a tree; a costume that
    // names the cap's option group and tree, and holds a piece; and a partner that names the
    // costume's piece. The objects are keyed from 0 in the order the records hold them.
    private static byte[] Records(byte treeFlag = 1, ushort treeMarker = 0x27AA, ushort optionGroupRef = 2, ushort treeRef = 0, ushort costumeKey = 4) =>
    [
        .. Encoded.UInt32(4),
        .. RenameCard,
        .. CapToTree, treeFlag, .. Encoded.UInt16(treeMarker), .. Encoded.UInt16(0), .. Bonus.ToBytes(), .. PartFieldsOf(1, 411),
        .. Encoded.UInt32(530_001), .. New(CostumeClass, 3), .. FieldsOf(530_001, "Idol", type: 22, field10: 4),
        .. Encoded.UInt32(1), .. Before(optionGroupRef), 1, .. Encoded.UInt16(0x27BB), .. Encoded.UInt16(treeRef), .. PartFieldsOf(0, 0),
        .. Encoded.UInt32(1), .. New(CostumeDataClass, costumeKey), 11, .. Encoded.Utf16("head_a"), .. Encoded.Utf16("skin_a"), .. Encoded.Utf16(string.Empty), .. Encoded.Utf16(string.Empty),
        .. Encoded.UInt32(540_001), .. New(PartnerClass, 5), .. FieldsOf(540_001, "Partner", type: 26, field10: 4),
        .. Encoded.UInt32(0), 0, .. PartFieldsOf(0, 0), .. Encoded.UInt32(1), .. Before(4),
    ];

    // Every form a place can take, keys the client's table would not give, the cap's out of
    // the order of the others', and fields at their edges. In the order the records hold them,
    // the objects are the card under the key 5, the cap, its two option groups, the costume,
    // its pieces under the keys 9 and 6, and the partner; the trees are the cap's, under the
    // key 3, and the partner's.
    private static ItemDefTable Varied()
    {
        var name = new DataNode("name", " head\n\ta & <b> ", [], []);
        var card = Item(590_001, type: 40) with { Name = "line\r\nbreak\ttab & <\"quotes\"> Rừng", Field14 = uint.MaxValue, SoulPoints = 100, Field2C = "x" };
        var cap = new ItemDefPart(
            Item(510_001, type: 12, field10: byte.MaxValue, optionGroups:
            [
                new ObjectPlace<ItemOptionGroupDef>(2, new ItemOptionGroupDef([new ItemOptionGroupEntry(byte.MaxValue, 0xFF7FFFFF, 0)])),
                new ObjectPlace<ItemOptionGroupDef>(3, new ItemOptionGroupDef([])),
            ],
            tree: new TreePlace(3, new DataNode("costume", string.Empty, [new NamedValue("exp", "1 & <2>")], [name]))),
            byte.MaxValue,
            ushort.MaxValue,
            0,
            1);
        var costume = new ItemDefCostume(
            new ItemDefPart(Item(530_001, type: 22, optionGroups: [new ObjectPlace<ItemOptionGroupDef>(3, null)], tree: new TreePlace(3, null)), 0, 0, 0, 0),
            [
                new ObjectPlace<ItemCostumeData>(9, new ItemCostumeData(11, "head_a", "skin_a", "y_gold+", string.Empty)),
                new ObjectPlace<ItemCostumeData>(6, new ItemCostumeData(byte.MaxValue, string.Empty, string.Empty, string.Empty, "z")),
            ]);
        var partner = new ItemDefPartner(
            new ItemDefPart(Item(540_001, type: 26, optionGroups: [new ObjectPlace<ItemOptionGroupDef>(2, null)], tree: new TreePlace(1, Bonus)), 0, 0, 0, 0),
            [new ObjectPlace<ItemCostumeData>(9, null), new ObjectPlace<ItemCostumeData>(6, null)]);
        return new ItemDefTable(
        [
            new ItemEntry(7, 5, card),
            new ItemEntry(600_000, 1, cap),
            new ItemEntry(530_001, 4, costume),
            new ItemEntry(540_001, 7, partner),
        ]);
    }

    private static ItemDef Item(
        uint id,
        string name = "",
        ushort type = 12,
        byte field10 = 0,
        IReadOnlyList<ObjectPlace<ItemOptionGroupDef>>? optionGroups = null,
        TreePlace? tree = null) =>
        new(
            Id: id,
            Name: name,
            Field10: field10,
            Type: type,
            Field14: 0,
            Field18: 0,
            Field1C: 1,
            Field1E: 0,
            Field1F: 0,
            Field20: string.Empty,
            Field30: string.Empty,
            SoulPoints: 0,
            Field28: 0,
            Field2C: string.Empty,
            OptionGroups: optionGroups ?? [],
            Tree: tree);

    private static byte[] New(uint recordClass, ushort objectKey) =>
        [.. Encoded.UInt16(0x47AA), .. Encoded.UInt32(recordClass), .. Encoded.UInt16(objectKey)];

    private static byte[] Before(ushort objectKey) => [.. Encoded.UInt16(0x47BB), .. Encoded.UInt16(objectKey)];

    // An item's fields before its option groups, those not given 0 or empty, but for the
    // 16-bit one after the type, which the client's items have as 1.
    private static byte[] FieldsOf(uint id, string name, ushort type, byte field10 = 0, string field20 = "", string field30 = "") =>
    [
        .. Encoded.UInt32(id), .. Encoded.Utf16(name), field10, .. Encoded.UInt16(type),
        .. Encoded.UInt32(0), .. Encoded.UInt32(0), .. Encoded.UInt16(1), 0, 0,
        .. Encoded.Utf16(field20), .. Encoded.Utf16(field30), .. Encoded.UInt32(0), .. Encoded.UInt32(0), .. Encoded.Utf16(string.Empty),
    ];

    // A worn item's own fields, the last two 0.
    private static byte[] PartFieldsOf(byte field44, ushort field46) =>
        [field44, .. Encoded.UInt16(field46), .. Encoded.UInt16(0), .. Encoded.UInt16(0)];

    // The records of one item whose tree is `tree`.
    private static byte[] WithTree(byte[] tree) =>
    [
        .. Encoded.UInt32(1), .. Encoded.UInt32(7), .. New(ItemDefClass, 0), .. FieldsOf(7, string.Empty, type: 12),
        .. Encoded.UInt32(0), 1, .. Encoded.UInt16(0x27AA), .. Encoded.UInt16(0), .. tree,
    ];

    // The bytes of a tree `levels` deep, each node the only child of the one above, built
    // without walking it.
    private static byte[] NestedTree(int levels)
    {
        var bytes = new List<byte>();
        for (var level = 1; level <= levels; level++)
        {
            bytes.AddRange([.. Encoded.Utf16("a"), .. Encoded.Utf16(string.Empty), .. Encoded.UInt32(0), .. Encoded.UInt32(level == levels ? 0u : 1u)]);
        }

        return [.. bytes];
    }

    private static DataNode NestedNode(int levels) =>
        levels == 1 ? new DataNode("a", string.Empty, [], []) : new DataNode("a", string.Empty, [], [NestedNode(levels - 1)]);

    // An item whose tree, in plain XML, is `levels` deep, on a line after the root's, so that a
    // refusal of the tree names a line of its own.
    private static byte[] NestedTreeXml(int levels)
    {
        var xml = new StringBuilder($"""{Open}<ItemDef id="7" {ItemFields}><Tree>""" + "\n");
        xml.Insert(xml.Length, "<a>", levels);
        xml.Insert(xml.Length, "</a>", levels);
        xml.Append($"""</Tree></ItemDef>{Close}""");
        return Encoding.UTF8.GetBytes(xml.ToString());
    }

    // An item of a class the client registers no item of.
    private sealed record OtherItem(ItemDef Fields) : ItemDef(Fields);
}
