using System.Text;
using OpenTaan.GameServer.DataSub;
using OpenTaan.Protocol.Data;

namespace OpenTaan.Tests.GameServer;

/// <summary>
/// The client's item drop table in each of its forms: its records, the client's own file of
/// them, their XML and the JSON of their rows. Every record is invented.
/// </summary>
public sealed class ItemDropTableTests
{
    // The client's item definition class, by the checksum of its name.
    private const uint ItemDefinitionClass = 0x18340418;

    private static readonly EnvelopeWrapping Wrapping = new(Compressed: true, ScrambleKey: 0x0BADF00D);

    private static readonly GameItemDef FirstItem = new(
        Key: 2561, ObjectKey: 0, ItemId: 2561, Field0A: 3, Field0C: 2, Field10: 599, Field14: "damage", Field18: 7, Field1C: 9);

    private static readonly ItemDropRow FirstRow = new(ItemId: 2561, MinQuality: 0, MaxQuality: 100, WeightAtMin: 10, WeightAtMax: 20);

    // Every kind of field at its edges: keys the client's table would not give, a text with
    // line breaks, a tab, markup characters and letters beyond ASCII, and negative numbers.
    private static readonly ItemDropTable Varied = new(
        [
            FirstItem,
            new GameItemDef(Key: 7, ObjectKey: 5, ItemId: 2562, Field0A: ushort.MaxValue, Field0C: 0, Field10: uint.MaxValue, Field14: "line\r\nbreak\ttab & <\"quotes\"> Rừng", Field18: 0, Field1C: 1),
            new GameItemDef(Key: 2563, ObjectKey: 2, ItemId: 2563, Field0A: 0, Field0C: 0, Field10: 0, Field14: string.Empty, Field18: 0, Field1C: 0),
        ],
        [
            FirstRow,
            new ItemDropRow(ItemId: 2562, MinQuality: -5, MaxQuality: int.MaxValue, WeightAtMin: int.MinValue, WeightAtMax: 0),
        ]);

    // One definition and one row, field by field, as the client reads them.
    private static readonly byte[] OneOfEach =
    [
        .. Encoded.UInt32(1),
        .. Encoded.UInt16(2561), .. Encoded.UInt16(0x47AA), .. Encoded.UInt32(ItemDefinitionClass), .. Encoded.UInt16(0),
        .. Encoded.UInt16(2561), .. Encoded.UInt16(3), .. Encoded.UInt16(2), .. Encoded.UInt32(599),
        .. Encoded.Utf16("damage"), .. Encoded.UInt32(7), .. Encoded.UInt32(9),
        .. Encoded.UInt32(1),
        .. Encoded.UInt16(2561), .. Encoded.Int32(0), .. Encoded.Int32(100), .. Encoded.Int32(10), .. Encoded.Int32(20),
    ];

    [Fact]
    public void TheRecordsAreTheDefinitionsAndThenTheRowsFieldByFieldAsTheClientReadsThem()
    {
        Assert.Null(ItemDropTable.TryRead(OneOfEach, out var table));

        Assert.Equal([FirstItem], table.Items);
        Assert.Equal([FirstRow], table.Drops);
        Assert.Equal(OneOfEach, table.ToRecords());
    }

    [Fact]
    public void ATableReadsBackFromItsRecordsToTheSameRecords()
    {
        var records = Varied.ToRecords();

        Assert.Null(ItemDropTable.TryRead(records, out var table));

        Assert.Equal(Varied.Items, table.Items);
        Assert.Equal(Varied.Drops, table.Drops);
        Assert.Equal(records, table.ToRecords());
    }

    [Fact]
    public void ATableWithNoDefinitionsAndNoRowsIsATable()
    {
        Assert.Null(ItemDropTable.TryRead([.. Encoded.UInt32(0), .. Encoded.UInt32(0)], out var table));

        Assert.Empty(table.Items);
        Assert.Empty(table.Drops);
    }

    [Theory]
    [InlineData(0x12345678u, (ushort)0x47AA)]
    [InlineData(ItemDefinitionClass, (ushort)0x47BB)]
    [InlineData(ItemDefinitionClass, (ushort)0x1234)]
    public void RecordsThatStartWithAnotherRecordAreRefusedAsNotTheItemDropTable(uint recordClass, ushort marker)
    {
        byte[] records = [.. OneOfEach];
        BitConverterWrite(records, 6, marker);
        BitConverterWrite(records, 8, recordClass);

        var problem = ItemDropTable.TryRead(records, out var table);

        Assert.Equal("it does not hold the client's item drop table, nor another table this server reads: its first record starts none of them", problem);
        Assert.Empty(table.Items);
    }

    [Fact]
    public void RecordsWithAKeyOfThirtyTwoBitsAreRefusedAsNotTheItemDropTable()
    {
        // As other tables of the client file their records.
        byte[] records = [.. Encoded.UInt32(1), .. Encoded.UInt32(2561), .. OneOfEach.AsSpan(6)];

        Assert.Contains("does not hold the client's item drop table", ItemDropTable.TryRead(records, out _), StringComparison.Ordinal);
    }

    [Fact]
    public void ALaterRecordThatNamesAnObjectReadBeforeItIsRefused()
    {
        byte[] records =
        [
            .. Encoded.UInt32(2), .. OneOfEach.AsSpan(4, OneOfEach.Length - 4 - 4 - ItemDropRowSize),
            .. Encoded.UInt16(2562), .. Encoded.UInt16(0x47BB), .. Encoded.UInt16(0),
            .. Encoded.UInt32(0),

            // As many bytes as a second definition would take at least, so the count holds.
            .. new byte[16],
        ];

        Assert.Contains("names an object read before it", ItemDropTable.TryRead(records, out _), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(20, "the count or length that ends at byte 4 is larger than the rest of them could hold")]
    [InlineData(46, "the field at byte 44 runs past their end")]
    [InlineData(50, "the field at byte 48 runs past their end")]
    public void RecordsThatEndEarlyAreRefused(int length, string expected)
    {
        var records = OneOfEach.AsSpan(0, length).ToArray();

        Assert.Contains(expected, ItemDropTable.TryRead(records, out _), StringComparison.Ordinal);
    }

    [Fact]
    public void BytesAfterTheLastRecordAreRefused()
    {
        Assert.Contains("bytes follow their last record", ItemDropTable.TryRead([.. OneOfEach, 0], out _), StringComparison.Ordinal);
    }

    [Fact]
    public void ACountLargerThanTheRestOfTheRecordsCouldHoldIsRefused()
    {
        byte[] records = [.. OneOfEach];
        BitConverterWrite(records, OneOfEach.Length - 4 - ItemDropRowSize, 0x10000000u);

        Assert.Contains("larger than the rest of them could hold", ItemDropTable.TryRead(records, out _), StringComparison.Ordinal);
    }

    [Fact]
    public void ATextThatIsNotValidUtf16IsRefused()
    {
        // A high surrogate with no low one after it, in place of the first letter.
        byte[] records = [.. OneOfEach];
        BitConverterWrite(records, 28, (ushort)0xD800);

        Assert.Contains("not valid UTF-16", ItemDropTable.TryRead(records, out _), StringComparison.Ordinal);
    }

    [Fact]
    public void TheClientsOwnFileIsTheSizeOfTheRestOfItThenTheEnvelope()
    {
        var file = OriginalFile.Write(OneOfEach, Wrapping);
        var envelope = DataEnvelope.Wrap(OneOfEach, Wrapping.Compressed, Wrapping.ScrambleKey);

        Assert.Equal([.. Encoded.UInt32((uint)envelope.Length), .. envelope], file);
        Assert.Null(OriginalFile.TryRead(file, out var records, out var wrapping));
        Assert.Equal(OneOfEach, records);
        Assert.Equal(Wrapping, wrapping);
    }

    [Fact]
    public void AnOwnFileWhoseEnvelopeIsDamagedIsRefused()
    {
        var file = OriginalFile.Write(OneOfEach, default);
        file[^1] ^= 0xFF;

        Assert.Contains("cannot be opened", OriginalFile.TryRead(file, out _, out _), StringComparison.Ordinal);
    }

    [Fact]
    public void AnOwnFileWhoseRecordsWouldBeLargerThanTheLimitIsRefused()
    {
        // A compressed envelope that claims more than the limit, refused from its header.
        byte[] envelope = [DataEnvelope.Signature, 0x01, 0, 0, 0, 0, .. Encoded.UInt32((uint)ClientDataFile.MaximumSize + 1), 0x78, 0x9C];

        Assert.Contains("larger than", OriginalFile.TryRead([.. Encoded.UInt32((uint)envelope.Length), .. envelope], out _, out _), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<ItemDropTable />", ClientDataFormat.Xml)]
    [InlineData("\uFEFF \r\n\t<?xml version=\"1.0\"?><ItemDropTable />", ClientDataFormat.Xml)]
    [InlineData("{ \"drops\": [] }", ClientDataFormat.Json)]
    [InlineData("\uFEFF\n  {}", ClientDataFormat.Json)]
    [InlineData("null", null)]
    [InlineData("[]", null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    public void AFilesFormatIsToldFromItsFirstCharacter(string text, ClientDataFormat? expected)
    {
        Assert.Equal(expected, ClientDataFile.FormatOf(Encoding.UTF8.GetBytes(text)));
    }

    [Fact]
    public void AFileIsTheClientsOwnWhenItStartsWithTheSizeOfTheRestOfItAndAnEnvelope()
    {
        var file = OriginalFile.Write(OneOfEach, default);

        Assert.Equal(ClientDataFormat.Original, ClientDataFile.FormatOf(file));
        Assert.Null(ClientDataFile.FormatOf(file.AsSpan(0, file.Length - 1)));
        Assert.Null(ClientDataFile.FormatOf([.. file, 0]));
        Assert.Null(ClientDataFile.FormatOf([.. file[..4], (byte)'T', .. file[5..]]));
    }

    [Fact]
    public void TheXmlConvertsBackToTheSameRecordsAndTheSameWrapping()
    {
        var xml = ItemDropTableXml.Write(Varied, Wrapping);

        Assert.Equal(ClientDataFormat.Xml, ClientDataFile.FormatOf(xml));
        Assert.Null(ItemDropTableXml.TryRead(xml, out var table, out var wrapping));
        Assert.Equal(Varied.ToRecords(), table.ToRecords());
        Assert.Equal(Wrapping, wrapping);
    }

    [Fact]
    public void TheXmlHasEveryFieldAndLeavesOutOnlyTheKeysTheClientsTableWouldGive()
    {
        string[] expected =
        [
            """<?xml version="1.0" encoding="utf-8"?>""",
            """<ItemDropTable compressed="true" scrambleKey="0x0BADF00D">""",
            """  <Items>""",
            """    <Item itemId="2561" field0A="3" field0C="2" field10="599" field14="damage" field18="7" field1C="9" />""",
            """    <Item key="7" objectKey="5" itemId="2562" field0A="65535" field0C="0" field10="4294967295" field14="line&#xD;&#xA;break&#x9;tab &amp; &lt;&quot;quotes&quot;&gt; Rừng" field18="0" field1C="1" />""",
            """    <Item itemId="2563" field0A="0" field0C="0" field10="0" field14="" field18="0" field1C="0" />""",
            """  </Items>""",
            """  <Drops>""",
            """    <Drop itemId="2561" minQuality="0" maxQuality="100" weightAtMin="10" weightAtMax="20" />""",
            """    <Drop itemId="2562" minQuality="-5" maxQuality="2147483647" weightAtMin="-2147483648" weightAtMax="0" />""",
            """  </Drops>""",
            """</ItemDropTable>""",
        ];

        var lines = Encoding.UTF8.GetString(ItemDropTableXml.Write(Varied, Wrapping)).Split('\n');

        string[] withoutTheComment = [lines[0], .. lines[2..]];
        Assert.StartsWith("<!--", lines[1], StringComparison.Ordinal);
        Assert.Equal(expected, withoutTheComment);
    }

    [Fact]
    public void AnXmlNumberMayBeHexadecimalAndAMissingKeyIsTheClientsOwn()
    {
        const string Xml = """
            <ItemDropTable compressed="false" scrambleKey="0">
              <Items>
                <Item itemId="0xA01" field0A="3" field0C="2" field10="0x257" field14="damage" field18="7" field1C="9" />
              </Items>
              <Drops>
                <Drop itemId="2561" minQuality="0" maxQuality="0x64" weightAtMin="10" weightAtMax="20" />
              </Drops>
            </ItemDropTable>
            """;

        Assert.Null(ItemDropTableXml.TryRead(Encoding.UTF8.GetBytes(Xml), out var table, out var wrapping));

        Assert.Equal(OneOfEach, table.ToRecords());
        Assert.Equal(new EnvelopeWrapping(Compressed: false, ScrambleKey: 0), wrapping);
    }

    [Theory]
    [InlineData("""<!DOCTYPE ItemDropTable [<!ENTITY e "boom">]><ItemDropTable compressed="true" scrambleKey="0"><Items /><Drops /></ItemDropTable>""", "not well-formed XML")]
    [InlineData("""<ItemDropTable compressed="true" scrambleKey="0"><Items />""", "not well-formed XML")]
    [InlineData("""<Table compressed="true" scrambleKey="0"><Items /><Drops /></Table>""", "the root is Table")]
    [InlineData("""<ItemDropTable xmlns="urn:x" compressed="true" scrambleKey="0"><Items /><Drops /></ItemDropTable>""", "not ItemDropTable")]
    [InlineData("""<ItemDropTable compressed="true"><Items /><Drops /></ItemDropTable>""", "ItemDropTable has no scrambleKey")]
    [InlineData("""<ItemDropTable compressed="1" scrambleKey="0"><Items /><Drops /></ItemDropTable>""", "compressed is 1, not true or false")]
    [InlineData("""<ItemDropTable compressed="true" scrambleKey="0" size="5"><Items /><Drops /></ItemDropTable>""", "has size, which it does not take")]
    [InlineData("""<ItemDropTable compressed="true" scrambleKey="0"><Drops /><Items /></ItemDropTable>""", "holds Items and then Drops, and nothing else")]
    [InlineData("""<ItemDropTable compressed="true" scrambleKey="0"><Items /></ItemDropTable>""", "holds Items and then Drops, and nothing else")]
    [InlineData("""<ItemDropTable compressed="true" scrambleKey="0"><Items /><Drops /><Drops /></ItemDropTable>""", "holds Items and then Drops, and nothing else")]
    [InlineData("""<ItemDropTable compressed="true" scrambleKey="0"><Rows /><Drops /></ItemDropTable>""", "holds Items and then Drops, and nothing else")]
    [InlineData("""<ItemDropTable compressed="true" scrambleKey="0"><Items>an item</Items><Drops /></ItemDropTable>""", "Items holds text")]
    [InlineData("""<ItemDropTable compressed="true" scrambleKey="0"><Items count="0" /><Drops /></ItemDropTable>""", "has count, which it does not take")]
    [InlineData("""<ItemDropTable compressed="true" scrambleKey="0"><Items><Drop itemId="1" minQuality="0" maxQuality="0" weightAtMin="0" weightAtMax="0" /></Items><Drops /></ItemDropTable>""", "Items holds Drop, where it holds only Item")]
    [InlineData("""<ItemDropTable compressed="true" scrambleKey="0"><Items><Item itemId="1" field0C="0" field10="0" field14="" field18="0" field1C="0" /></Items><Drops /></ItemDropTable>""", "line 1: Item has no field0A")]
    [InlineData("""<ItemDropTable compressed="true" scrambleKey="0"><Items><Item itemId="1" field0A="65536" field0C="0" field10="0" field14="" field18="0" field1C="0" /></Items><Drops /></ItemDropTable>""", "field0A is 65536, which is no number its field holds")]
    [InlineData("""<ItemDropTable compressed="true" scrambleKey="0"><Items><Item itemId="-1" field0A="0" field0C="0" field10="0" field14="" field18="0" field1C="0" /></Items><Drops /></ItemDropTable>""", "itemId is -1, which is no number its field holds")]
    [InlineData("""<ItemDropTable compressed="true" scrambleKey="0"><Items><Item itemId=" 1" field0A="0" field0C="0" field10="0" field14="" field18="0" field1C="0" /></Items><Drops /></ItemDropTable>""", "itemId is  1, which is no number its field holds")]
    [InlineData("""<ItemDropTable compressed="true" scrambleKey="0"><Items /><Drops><Drop itemId="1" minQuality="0" maxQuality="0" weightAtMin="ten" weightAtMax="0" /></Drops></ItemDropTable>""", "weightAtMin is ten, which is no number its field holds")]
    [InlineData("""<ItemDropTable compressed="true" scrambleKey="0"><Items /><Drops><Drop itemId="1" minQuality="0" maxQuality="0" weightAtMin="0" weightAtMax="0" weight="0" /></Drops></ItemDropTable>""", "Drop has weight, which it does not take")]
    public void XmlThatIsNotTheTableIsRefusedSayingWhy(string xml, string expected)
    {
        var problem = ItemDropTableXml.TryRead(Encoding.UTF8.GetBytes(xml), out var table, out _);

        Assert.Contains(expected, problem, StringComparison.Ordinal);
        Assert.Empty(table.Items);
    }

    [Fact]
    public void TheJsonHoldsTheRowsAlone()
    {
        const string Expected = """
            {
              "drops": [
                {
                  "itemId": 2561,
                  "minQuality": 0,
                  "maxQuality": 100,
                  "weightAtMin": 10,
                  "weightAtMax": 20
                }
              ]
            }
            """;

        var json = ItemDropTableJson.Write([FirstRow]);

        Assert.Equal(Expected, Encoding.UTF8.GetString(json));
        Assert.Null(ItemDropTableJson.TryRead(json, out var drops));
        Assert.Equal([FirstRow], drops);
    }

    [Fact]
    public void JsonWithANullRowIsRefused()
    {
        Assert.Contains("null", ItemDropTableJson.TryRead("""{ "drops": [ null ] }"""u8, out var drops), StringComparison.Ordinal);
        Assert.Empty(drops);
    }

    [Fact]
    public void TheSameTableInEveryFormatGivesTheSameRows()
    {
        byte[][] files =
        [
            OriginalFile.Write(Varied.ToRecords(), Wrapping),
            ItemDropTableXml.Write(Varied, Wrapping),
            ItemDropTableJson.Write(Varied.Drops),
        ];

        foreach (var file in files)
        {
            Assert.Null(ItemDropTable.TryReadDrops(file, out var drops));
            Assert.Equal(Varied.Drops, drops);
        }
    }

    [Theory]
    [InlineData(ClientDataFormat.Original, "cannot be opened")]
    [InlineData(ClientDataFormat.Xml, "line 1: the root is Table, not ItemDropTable")]
    [InlineData(ClientDataFormat.Json, "rows")]
    public void AFileInAFormatThatDoesNotHoldTheTableIsRefusedSayingWhy(ClientDataFormat format, string expected)
    {
        var file = format switch
        {
            ClientDataFormat.Original => Damaged(OriginalFile.Write(OneOfEach, Wrapping)),
            ClientDataFormat.Xml => Encoding.UTF8.GetBytes("""<Table compressed="true" scrambleKey="0"><Items /><Drops /></Table>"""),
            _ => Encoding.UTF8.GetBytes("""{ "rows": [] }"""),
        };

        Assert.Contains(expected, ItemDropTable.TryReadDrops(file, out var drops), StringComparison.Ordinal);
        Assert.Empty(drops);

        static byte[] Damaged(byte[] file)
        {
            file[^1] ^= 0xFF;
            return file;
        }
    }

    [Fact]
    public void AFileInNoFormatIsRefused()
    {
        Assert.Equal("it is not the client's own file, nor XML, nor JSON", ItemDropTable.TryReadDrops("rows"u8, out var drops));
        Assert.Empty(drops);
    }

    [Fact]
    public void TheClientsOwnFileOfAnotherTableIsRefusedAsNotTheItemDropTable()
    {
        byte[] records = [.. OneOfEach];
        BitConverterWrite(records, 8, 0x12345678u);

        var problem = ItemDropTable.TryReadDrops(OriginalFile.Write(records, Wrapping), out _);

        Assert.Contains("does not hold the client's item drop table", problem, StringComparison.Ordinal);
    }

    private const int ItemDropRowSize = sizeof(ushort) + (4 * sizeof(int));

    private static void BitConverterWrite(byte[] bytes, int offset, ushort value) =>
        Encoded.UInt16(value).CopyTo(bytes, offset);

    private static void BitConverterWrite(byte[] bytes, int offset, uint value) =>
        Encoded.UInt32(value).CopyTo(bytes, offset);
}
