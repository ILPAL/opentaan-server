using System.Text;
using OpenTaan.GameServer.DataSub;
using OpenTaan.Protocol.Data;

namespace OpenTaan.Tests.GameServer;

/// <summary>
/// The client's shop table in each of its forms: its records, the client's own file of them,
/// their XML and the JSON of the rows the server sells. Every record is invented.
/// </summary>
public sealed class ShopTableTests
{
    // The client's stock and row classes, by the checksum of their names.
    private const uint StockClass = 0x0DF50313;
    private const uint RowClass = 0x11C503A2;

    private const string StockFields = """field18="0" field1C="" field20="" field24="" minimumLevel="0" field2A="0" """;
    private const string RowFields = """firstItemId="1" firstQuantity="1" firstDays="0" secondItemId="0" secondQuantity="0" secondDays="0" bingoCardId="0" givenGold="0" currency="0" price="1" field30="0" field34="" field38="1" """;

    private static readonly EnvelopeWrapping Wrapping = new(Compressed: true, ScrambleKey: 0x0BADF00D);

    // A stock the shop lists with one row, a reference to that row in the second map, and a
    // row no stock lists, whose stock is written in it: field by field, as the client reads
    // them.
    private static readonly byte[] OneOfEach =
    [
        .. Encoded.UInt32(1),
        .. Encoded.UInt32(101), .. New(StockClass, 0), .. StockFieldsOf(101, "Rose", "rose_icon", "A rose", field2A: 0),
        .. Encoded.UInt32(1),
        .. New(RowClass, 1), .. Encoded.UInt32(125), .. Before(0),
        .. RowFieldsOf(first: (520_001, 1, 7), second: (0, 0, 0), currency: 0, price: 4000, field34: "TAAN01", field38: 1, field24: 2400),
        .. Encoded.UInt32(2),
        .. Encoded.UInt32(125), .. Before(1),
        .. Encoded.UInt32(1651), .. New(RowClass, 2), .. Encoded.UInt32(1651),
        .. New(StockClass, 3), .. StockFieldsOf(110, "Lily", string.Empty, string.Empty, field2A: 2), .. Encoded.UInt32(0),
        .. RowFieldsOf(first: (520_002, 0, 30), second: (530_001, 5, 0), currency: 1, price: 900, field34: string.Empty, field38: 0, field24: 0),
    ];

    [Fact]
    public void TheRecordsAreTheListedStocksAndThenEveryRowFieldByFieldAsTheClientReadsThem()
    {
        Assert.Null(ShopTable.TryRead(OneOfEach, out var table));

        var stockEntry = Assert.Single(table.Stocks);
        var stock = stockEntry.Place.Written!;
        Assert.Equal((101u, (ushort)0), (stockEntry.Key, stockEntry.Place.ObjectKey));
        Assert.Equal((101u, (ushort)10, "Rose", "rose_icon", "A rose", (ushort)1, (byte)0), (stock.Id, stock.Field18, stock.Field1C, stock.Field20, stock.Field24, stock.MinimumLevel, stock.Field2A));
        var listed = Assert.Single(stock.Rows);
        Assert.Equal(
            new StockInst(125, new ObjectPlace<StockDef>(0, null), 520_001, 1, 7, 0, 0, 0, BingoCardId: 0, GivenGold: 2400, Currency: 0, Price: 4000, Field30: 0, Field34: "TAAN01", Field38: 1),
            listed.Written);

        Assert.Equal([125u, 1651u], table.Rows.Select(entry => entry.Key));
        Assert.Equal(new ObjectPlace<StockInst>(1, null), table.Rows[0].Place);
        Assert.Same(listed.Written, table.Resolve(table.Rows[0].Place));
        var unlisted = table.Rows[1].Place.Written!;
        Assert.Equal((110u, (ushort)3), (unlisted.Stock.Written!.Id, unlisted.Stock.ObjectKey));
        Assert.Empty(unlisted.Stock.Written.Rows);

        Assert.Equal(OneOfEach, table.ToRecords());
    }

    [Fact]
    public void ATableWithEveryFormOfPlaceReadsBackFromItsRecordsToTheSameRecords()
    {
        var records = Varied().ToRecords();

        Assert.Null(ShopTable.TryRead(records, out var table));

        Assert.Equal(records, table.ToRecords());
    }

    [Fact]
    public void ATableWithNoStocksAndNoRowsIsATable()
    {
        Assert.Null(ShopTable.TryRead([.. Encoded.UInt32(0), .. Encoded.UInt32(0)], out var table));

        Assert.Empty(table.Stocks);
        Assert.Empty(table.Rows);
    }

    [Fact]
    public void TheRecordsOfTheItemDropTableAreRefusedNamingIt()
    {
        byte[] drops = [.. Encoded.UInt32(1), .. Encoded.UInt16(2561), .. New(0x18340418, 0), .. new byte[22], .. Encoded.UInt32(0)];

        Assert.Equal("it holds the client's item drop table, not the client's shop table", ShopTable.TryRead(drops, out var table));
        Assert.Equal("it holds the client's shop table, not the client's item drop table", ItemDropTable.TryRead(OneOfEach, out _));
        Assert.Empty(table.Stocks);
    }

    [Fact]
    public void RecordsOfNoTableTheServerReadsAreRefusedSayingSo()
    {
        byte[] records = [.. Encoded.UInt32(1), .. Encoded.UInt32(101), .. New(RowClass, 0)];

        Assert.Equal(
            "it does not hold the client's shop table, nor another table this server reads: its first record starts none of them",
            ShopTable.TryRead(records, out _));
    }

    [Theory]
    [InlineData((ushort)9, (ushort)1, "a place for a stock names the key 9, which no object before it has")]
    [InlineData((ushort)1, (ushort)1, "a place for a stock names the key 1, which an object of another class has")]
    [InlineData((ushort)0, (ushort)0, "two objects have the key 0")]
    public void APlaceThatNamesNoObjectBeforeItOrOneOfAnotherClassOrAKeyTakenIsRefused(ushort rowsStock, ushort rowKey, string expected)
    {
        byte[] records =
        [
            .. Encoded.UInt32(1),
            .. Encoded.UInt32(101), .. New(StockClass, 0), .. StockFieldsOf(101, "Rose", string.Empty, string.Empty, field2A: 0),
            .. Encoded.UInt32(1),
            .. New(RowClass, rowKey), .. Encoded.UInt32(125), .. Before(rowsStock), .. RowFieldsOf((1, 1, 0), (0, 0, 0)),
            .. Encoded.UInt32(0),
        ];

        Assert.Equal($"its records cannot be read as the client's shop table: {expected}", ShopTable.TryRead(records, out var table));
        Assert.Empty(table.Stocks);
    }

    [Fact]
    public void TwoStocksOrTwoRowsWithOneIdAreRefused()
    {
        byte[] stocks =
        [
            .. Encoded.UInt32(2),
            .. Encoded.UInt32(101), .. New(StockClass, 0), .. StockFieldsOf(101, string.Empty, string.Empty, string.Empty, field2A: 0), .. Encoded.UInt32(0),
            .. Encoded.UInt32(102), .. New(StockClass, 1), .. StockFieldsOf(101, string.Empty, string.Empty, string.Empty, field2A: 0), .. Encoded.UInt32(0),
            .. Encoded.UInt32(0),
        ];
        byte[] rows =
        [
            .. OneOfEach[..142],
            .. Encoded.UInt32(2),
            .. Encoded.UInt32(125), .. Before(1),
            .. Encoded.UInt32(126), .. New(RowClass, 2), .. Encoded.UInt32(125), .. Before(0), .. RowFieldsOf((1, 1, 0), (0, 0, 0)),
        ];

        Assert.Contains("two stocks have the id 101", ShopTable.TryRead(stocks, out _), StringComparison.Ordinal);
        Assert.Contains("two rows have the id 125", ShopTable.TryRead(rows, out _), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData((ushort)0x1234, RowClass, "the record before byte 81 does not start as an object does")]
    [InlineData((ushort)0x47AA, StockClass, "the record before byte 85 is of a class the table does not hold there")]
    public void APlaceThatIsNoObjectOrOneOfTheWrongClassIsRefused(ushort marker, uint recordClass, string expected)
    {
        byte[] records = [.. OneOfEach];
        Encoded.UInt16(marker).CopyTo(records, 79);
        Encoded.UInt32(recordClass).CopyTo(records, 81);

        Assert.Contains(expected, ShopTable.TryRead(records, out _), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(100, "the field at byte 99 runs past their end")]
    [InlineData(245, "the field at byte 245 runs past their end")]
    public void RecordsThatEndEarlyAreRefused(int length, string expected)
    {
        Assert.Contains(expected, ShopTable.TryRead(OneOfEach.AsSpan(0, length), out _), StringComparison.Ordinal);
    }

    [Fact]
    public void BytesAfterTheLastRecordOrACountTheRestCouldNotHoldAreRefused()
    {
        byte[] counted = [.. OneOfEach];
        Encoded.UInt32(0x10000000).CopyTo(counted, 142);

        Assert.Contains("bytes follow their last record, from byte 246", ShopTable.TryRead([.. OneOfEach, 0], out _), StringComparison.Ordinal);
        Assert.Contains("the count or length that ends at byte 146 is larger than the rest of them could hold", ShopTable.TryRead(counted, out _), StringComparison.Ordinal);
    }

    [Fact]
    public void ATextThatIsNotValidUtf16IsRefused()
    {
        // A high surrogate with no low one after it, in place of the first letter of the name.
        byte[] records = [.. OneOfEach];
        Encoded.UInt16(0xD800).CopyTo(records, 26);

        Assert.Contains("the text that ends at byte 34 is not valid UTF-16", ShopTable.TryRead(records, out _), StringComparison.Ordinal);
    }

    [Fact]
    public void ObjectsNestedDeeperThanTheTablesHoldThemAreRefusedAndOnesJustShallowerAreNot()
    {
        Assert.Null(ShopTable.TryRead(Nested(ShopTable.MostNesting - 1), out _));
        Assert.Equal(
            $"its records cannot be read as the client's shop table: its objects nest more than {ShopTable.MostNesting} deep",
            ShopTable.TryRead(Nested(ShopTable.MostNesting), out _));
    }

    [Fact]
    public void RecordsNestedThousandsDeepAreRefusedWithoutReadingThemAllTheWayDown()
    {
        Assert.Equal(
            $"its records cannot be read as the client's shop table: its objects nest more than {ShopTable.MostNesting} deep",
            ShopTable.TryRead(Nested(50_000), out _));
    }

    [Fact]
    public void ATableIsMadeOnlyOfPlacesThatHoldOrNameAnObjectOfTheirClass()
    {
        var problem = Assert.Throws<ArgumentException>(() => new ShopTable([new KeyedPlace<StockDef>(1, new ObjectPlace<StockDef>(4, null))], []));

        Assert.Contains("a place for a stock names the key 4, which no object before it has", problem.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheServerSellsTheListedRowsThatGiveAnItemAndNoBingoCardAndARowNoStockListsIsNotSold()
    {
        const string Expected = """
            {
              "rows": [
                {
                  "shopItemId": 10,
                  "currency": "Gold",
                  "price": 4000,
                  "items": [
                    {
                      "itemId": 520001,
                      "quantity": 1,
                      "days": 7
                    }
                  ]
                },
                {
                  "shopItemId": 11,
                  "currency": "Gold",
                  "price": 100,
                  "items": [],
                  "bingoCardId": 7
                },
                {
                  "shopItemId": 13,
                  "currency": "Cash",
                  "price": 900,
                  "items": [
                    {
                      "itemId": 520002,
                      "quantity": 1,
                      "days": 30
                    },
                    {
                      "itemId": 530001,
                      "quantity": 5
                    }
                  ],
                  "givenGold": 27000
                },
                {
                  "shopItemId": 14,
                  "currency": "LeagueMoney",
                  "price": 50,
                  "items": [
                    {
                      "itemId": 520003,
                      "quantity": 2
                    }
                  ]
                },
                {
                  "shopItemId": 15,
                  "currency": "Gold",
                  "price": 300,
                  "items": [
                    {
                      "itemId": 520006,
                      "quantity": 1
                    }
                  ],
                  "bingoCardId": 8
                },
                {
                  "shopItemId": 16,
                  "currency": "Gold",
                  "price": 700,
                  "items": [],
                  "bingoCardId": 9,
                  "minimumLevel": 51
                }
              ]
            }
            """;

        Assert.Null(Listing().TryGetListedRows(out var rows));

        Assert.Equal(Expected, Encoding.UTF8.GetString(ShopTableJson.Write(rows)));
    }

    [Fact]
    public void ARowThatGivesASecondItemAndNoFirstIsRefused()
    {
        var table = new ShopTable(
            [new KeyedPlace<StockDef>(1, new ObjectPlace<StockDef>(0, Stock(1, new ObjectPlace<StockInst>(1, Row(15, Before<StockDef>(0), second: (530_001, 5, 0))))))],
            []);

        Assert.Equal("row 15 gives a second item and no first, which the client's rows never do", table.TryGetListedRows(out var rows));
        Assert.Empty(rows);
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
        var xml = ShopTableXml.Write(Varied(), Wrapping);

        Assert.Equal(ClientDataFormat.Xml, ClientDataFile.FormatOf(xml));
        Assert.Null(ShopTableXml.TryRead(xml, out var table, out var wrapping));
        Assert.Equal(Varied().ToRecords(), table.ToRecords());
        Assert.Equal(Wrapping, wrapping);
    }

    [Fact]
    public void TheXmlHasEveryFieldAndNamesWhatARowIsOfOnlyWhereItIsNotTheStockHoldingIt()
    {
        string[] expected =
        [
            """<?xml version="1.0" encoding="utf-8"?>""",
            """<ShopTable compressed="true" scrambleKey="0x0BADF00D">""",
            """  <Stocks>""",
            """    <Stock id="101" field18="10" field1C="Rose" field20="rose_icon" field24="A rose" minimumLevel="1" field2A="0">""",
            """      <Row id="125" firstItemId="520001" firstQuantity="1" firstDays="7" secondItemId="0" secondQuantity="0" secondDays="0" bingoCardId="0" givenGold="2400" currency="0" price="4000" field30="0" field34="TAAN01" field38="1" />""",
            """    </Stock>""",
            """  </Stocks>""",
            """  <Rows>""",
            """    <RowRef id="125" />""",
            """    <Row id="1651" firstItemId="520002" firstQuantity="0" firstDays="30" secondItemId="530001" secondQuantity="5" secondDays="0" bingoCardId="0" givenGold="0" currency="1" price="900" field30="0" field34="" field38="0">""",
            """      <Stock id="110" field18="10" field1C="Lily" field20="" field24="" minimumLevel="1" field2A="2" />""",
            """    </Row>""",
            """  </Rows>""",
            """</ShopTable>""",
        ];
        Assert.Null(ShopTable.TryRead(OneOfEach, out var table));

        var lines = Encoding.UTF8.GetString(ShopTableXml.Write(table, Wrapping)).Split('\n');

        string[] withoutTheComment = [lines[0], .. lines[2..]];
        Assert.StartsWith("<!--", lines[1], StringComparison.Ordinal);
        Assert.Equal(expected, withoutTheComment);
    }

    [Fact]
    public void TheXmlWritesKeysTheClientsTableWouldNotGiveAndNamesEachObjectWrittenBeforeByItsId()
    {
        var xml = Encoding.UTF8.GetString(ShopTableXml.Write(Varied(), Wrapping));

        Assert.Contains("""<Stock id="101" field18="10" field1C="line&#xD;&#xA;break&#x9;tab &amp; &lt;&quot;quotes&quot;&gt; Rừng" """, xml, StringComparison.Ordinal);
        Assert.Contains("""<Row objectKey="9" id="126" """, xml, StringComparison.Ordinal);
        Assert.Contains("""<Row id="127" stock="101" """, xml, StringComparison.Ordinal);
        Assert.Contains("""<RowRef id="125" />""", xml, StringComparison.Ordinal);
        Assert.Contains("""<StockRef key="7" id="102" />""", xml, StringComparison.Ordinal);
        Assert.Contains("""<Row key="999" id="1651" stock="102" """, xml, StringComparison.Ordinal);
        Assert.Contains("""<Row id="129" stock="101" """, xml, StringComparison.Ordinal);
    }

    [Fact]
    public void AnXmlNumberMayBeHexadecimalAndAMissingKeyIsTheClientsOwn()
    {
        const string Xml = $"""
            <ShopTable compressed="false" scrambleKey="0">
              <Stocks>
                <Stock id="0x65" field18="10" field1C="Rose" field20="rose_icon" field24="A rose" minimumLevel="1" field2A="0">
                  <Row id="125" firstItemId="0x7EF41" firstQuantity="1" firstDays="7" secondItemId="0" secondQuantity="0" secondDays="0" bingoCardId="0" givenGold="2400" currency="0" price="4000" field30="0" field34="TAAN01" field38="1" />
                </Stock>
              </Stocks>
              <Rows>
                <RowRef id="125" />
                <Row id="1651" firstItemId="520002" firstQuantity="0" firstDays="30" secondItemId="530001" secondQuantity="5" secondDays="0" bingoCardId="0" givenGold="0" currency="1" price="900" field30="0" field34="" field38="0">
                  <Stock id="110" field18="10" field1C="Lily" field20="" field24="" minimumLevel="1" field2A="2" />
                </Row>
              </Rows>
            </ShopTable>
            """;

        Assert.Null(ShopTableXml.TryRead(Encoding.UTF8.GetBytes(Xml), out var table, out var wrapping));

        Assert.Equal(OneOfEach, table.ToRecords());
        Assert.Equal(new EnvelopeWrapping(Compressed: false, ScrambleKey: 0), wrapping);
    }

    [Theory]
    [InlineData("""<Table compressed="true" scrambleKey="0"><Stocks /><Rows /></Table>""", "line 1: the root is Table, not ShopTable")]
    [InlineData("""<ShopTable compressed="true" scrambleKey="0"><Rows /><Stocks /></ShopTable>""", "ShopTable holds Stocks and then Rows, and nothing else")]
    [InlineData("""<ShopTable compressed="true" scrambleKey="0"><Stocks /></ShopTable>""", "ShopTable holds Stocks and then Rows, and nothing else")]
    [InlineData($"""<ShopTable compressed="true" scrambleKey="0"><Stocks><Row id="7" {RowFields}/></Stocks><Rows /></ShopTable>""", "Stocks holds Row, where it holds only Stock or StockRef")]
    [InlineData($"""<ShopTable compressed="true" scrambleKey="0"><Stocks /><Rows><Stock id="5" {StockFields}/></Rows></ShopTable>""", "Rows holds Stock, where it holds only Row or RowRef")]
    [InlineData("""<ShopTable compressed="true" scrambleKey="0"><Stocks><StockRef id="5" /></Stocks><Rows /></ShopTable>""", "StockRef names the Stock 5, which no Stock before it is")]
    [InlineData("""<ShopTable compressed="true" scrambleKey="0"><Stocks /><Rows><RowRef id="7" /></Rows></ShopTable>""", "RowRef names the Row 7, which no Row before it is")]
    [InlineData($"""<ShopTable compressed="true" scrambleKey="0"><Stocks /><Rows><Row id="7" {RowFields}/></Rows></ShopTable>""", "Row is in no Stock, so it names its stock or holds its Stock")]
    [InlineData($"""<ShopTable compressed="true" scrambleKey="0"><Stocks /><Rows><Row id="7" stock="5" {RowFields}/></Rows></ShopTable>""", "Row names the Stock 5, which no Stock before it is")]
    [InlineData($"""<ShopTable compressed="true" scrambleKey="0"><Stocks><Stock id="5" {StockFields}/></Stocks><Rows><Row id="7" stock="5" {RowFields}><Stock id="6" {StockFields}/></Row></Rows></ShopTable>""", "Row names its stock or holds one Stock, not both nor more")]
    [InlineData($"""<ShopTable compressed="true" scrambleKey="0"><Stocks /><Rows><Row id="7" {RowFields}><Stock id="5" {StockFields}/><Stock id="6" {StockFields}/></Row></Rows></ShopTable>""", "Row names its stock or holds one Stock, not both nor more")]
    [InlineData($"""<ShopTable compressed="true" scrambleKey="0"><Stocks><Stock id="5" {StockFields}/><Stock id="5" {StockFields}/></Stocks><Rows /></ShopTable>""", "a Stock before this one has the id 5")]
    [InlineData($"""<ShopTable compressed="true" scrambleKey="0"><Stocks><Stock id="5" {StockFields}><Row id="7" {RowFields}/><Row id="7" {RowFields}/></Stock></Stocks><Rows /></ShopTable>""", "a Row before this one has the id 7")]
    [InlineData($"""<ShopTable compressed="true" scrambleKey="0"><Stocks><Stock id="5" {StockFields}/><StockRef id="5" field18="0" /></Stocks><Rows /></ShopTable>""", "StockRef has field18, which it does not take")]
    [InlineData($"""<ShopTable compressed="true" scrambleKey="0"><Stocks><Stock id="5" {StockFields}/><StockRef id="5"><Row id="7" {RowFields}/></StockRef></Stocks><Rows /></ShopTable>""", "StockRef holds Row, where it holds nothing")]
    [InlineData($"""<ShopTable compressed="true" scrambleKey="0"><Stocks /><Rows><Row id="7" {RowFields}><Stock key="3" id="5" {StockFields}/></Row></Rows></ShopTable>""", "Stock has key, which it does not take")]
    [InlineData($"""<ShopTable compressed="true" scrambleKey="0"><Stocks><Stock id="5" {StockFields}>a row</Stock></Stocks><Rows /></ShopTable>""", "Stock holds text, where it holds only elements")]
    [InlineData($"""<ShopTable compressed="true" scrambleKey="0"><Stocks><Stock id="5" {StockFields}><Row id="7" firstItemId="1" /></Stock></Stocks><Rows /></ShopTable>""", "Row has no firstQuantity")]
    [InlineData($"""<ShopTable compressed="true" scrambleKey="0"><Stocks><Stock id="5" field18="65536" field1C="" field20="" field24="" minimumLevel="0" field2A="0" /></Stocks><Rows /></ShopTable>""", "field18 is 65536, which is no number its field holds")]
    [InlineData($"""<ShopTable compressed="true" scrambleKey="0"><Stocks><Stock id="5" {StockFields} price="1" /></Stocks><Rows /></ShopTable>""", "Stock has price, which it does not take")]
    [InlineData($"""<ShopTable compressed="true" scrambleKey="0"><Stocks><Stock id="5" objectKey="1" {StockFields}><Row id="7" {RowFields}/></Stock></Stocks><Rows /></ShopTable>""", "two objects have the key 1")]
    public void XmlThatIsNotTheTableIsRefusedSayingWhy(string xml, string expected)
    {
        var problem = ShopTableXml.TryRead(Encoding.UTF8.GetBytes(xml), out var table, out _);

        Assert.Contains(expected, problem, StringComparison.Ordinal);
        Assert.Empty(table.Stocks);
    }

    [Fact]
    public void XmlThatNestsObjectsDeeperThanTheTablesHoldThemIsRefusedAndXmlJustShallowerIsNot()
    {
        Assert.Null(ShopTableXml.TryRead(NestedXml(ShopTable.MostNesting), out var table, out _));
        Assert.Null(ShopTable.TryRead(table.ToRecords(), out _));

        Assert.Contains(
            $"its objects nest more than {ShopTable.MostNesting} deep",
            ShopTableXml.TryRead(NestedXml(ShopTable.MostNesting + 1), out _, out _),
            StringComparison.Ordinal);
    }

    [Fact]
    public void XmlWhoseDeepestRowIsOfTheStockHoldingItOneLevelTooDeepIsRefused()
    {
        // The row's stock is a place too, one deeper than the row, though no element says so.
        Assert.Null(ShopTableXml.TryRead(NestedXml(ShopTable.MostNesting - 1, fromStocks: true), out _, out _));
        Assert.Contains(
            $"line 1: its objects nest more than {ShopTable.MostNesting} deep",
            ShopTableXml.TryRead(NestedXml(ShopTable.MostNesting, fromStocks: true), out _, out _),
            StringComparison.Ordinal);
    }

    [Fact]
    public void XmlNestedThousandsDeepIsRefusedWithoutReadingItAllTheWayDown()
    {
        Assert.Contains(
            $"its objects nest more than {ShopTable.MostNesting} deep",
            ShopTableXml.TryRead(NestedXml(20_000), out _, out _),
            StringComparison.Ordinal);
    }

    [Fact]
    public void JsonWithANullRowOrANullItemIsRefused()
    {
        Assert.Contains("A row is null", ShopTableJson.TryRead("""{ "rows": [ null ] }"""u8, out var rows), StringComparison.Ordinal);
        Assert.Contains(
            "An item of row 7 is null",
            ShopTableJson.TryRead("""{ "rows": [ { "shopItemId": 7, "currency": "Gold", "price": 1, "items": [ null ] } ] }"""u8, out _),
            StringComparison.Ordinal);
        Assert.Empty(rows);
    }

    [Fact]
    public void TheSameTableInEveryFormatGivesTheSameRows()
    {
        var table = Listing();
        Assert.Null(table.TryGetListedRows(out var listed));
        byte[][] files =
        [
            OriginalFile.Write(table.ToRecords(), Wrapping),
            ShopTableXml.Write(table, Wrapping),
            ShopTableJson.Write(listed),
        ];

        foreach (var file in files)
        {
            Assert.Null(ShopTable.TryReadRows(file, out var rows));
            Assert.Equal(ShopTableJson.Write(listed), ShopTableJson.Write(rows));
        }
    }

    [Theory]
    [InlineData(ClientDataFormat.Original, "cannot be opened")]
    [InlineData(ClientDataFormat.Xml, "line 1: the root is ItemDropTable, not ShopTable")]
    [InlineData(ClientDataFormat.Json, "drops")]
    public void AFileInAFormatThatDoesNotHoldTheTableIsRefusedSayingWhy(ClientDataFormat format, string expected)
    {
        var file = format switch
        {
            ClientDataFormat.Original => Damaged(OriginalFile.Write(OneOfEach, Wrapping)),
            ClientDataFormat.Xml => Encoding.UTF8.GetBytes("""<ItemDropTable compressed="true" scrambleKey="0"><Items /><Drops /></ItemDropTable>"""),
            _ => Encoding.UTF8.GetBytes("""{ "drops": [] }"""),
        };

        Assert.Contains(expected, ShopTable.TryReadRows(file, out var rows), StringComparison.Ordinal);
        Assert.Empty(rows);

        static byte[] Damaged(byte[] file)
        {
            file[^1] ^= 0xFF;
            return file;
        }
    }

    [Fact]
    public void AFileInNoFormatIsRefused()
    {
        Assert.Equal("it is not the client's own file, nor XML, nor JSON", ShopTable.TryReadRows("rows"u8, out var rows));
        Assert.Empty(rows);
    }

    // Every form a place can take, keys the client's table would not give, and fields at
    // their edges. In the order the records hold them, the objects are stock 101, row 125,
    // row 126 under the key 9, stock 102, row 127, row 1651, row 128, stock 110 and row 129.
    private static ShopTable Varied()
    {
        var stock102 = Stock(102,
            new ObjectPlace<StockInst>(4, Row(127, Before<StockDef>(0), first: (520_003, 2, 0), currency: 2, price: 50)),
            new ObjectPlace<StockInst>(1, null));
        var stock101 = new StockDef(
            Id: 101,
            Field18: 10,
            Field1C: "line\r\nbreak\ttab & <\"quotes\"> Rừng",
            Field20: string.Empty,
            Field24: string.Empty,
            MinimumLevel: ushort.MaxValue,
            Field2A: byte.MaxValue,
            Rows:
            [
                new ObjectPlace<StockInst>(1, Row(125, Before<StockDef>(0), first: (520_001, 1, 7), price: 4000)),
                new ObjectPlace<StockInst>(9, Row(126, new ObjectPlace<StockDef>(3, stock102))),
            ]);
        return new ShopTable(
            [
                new KeyedPlace<StockDef>(101, new ObjectPlace<StockDef>(0, stock101)),
                new KeyedPlace<StockDef>(7, Before<StockDef>(3)),
            ],
            [
                new KeyedPlace<StockInst>(125, Before<StockInst>(1)),
                new KeyedPlace<StockInst>(999, new ObjectPlace<StockInst>(5, Row(1651, Before<StockDef>(3), first: (520_002, 0, 30), second: (530_001, 5, 0), currency: 1, price: uint.MaxValue, givenGold: uint.MaxValue - 1))),
                new KeyedPlace<StockInst>(128, new ObjectPlace<StockInst>(6, Row(128, new ObjectPlace<StockDef>(7, Stock(110)), bingoCardId: 7))),
                new KeyedPlace<StockInst>(129, new ObjectPlace<StockInst>(8, Row(129, Before<StockDef>(0), first: (520_004, 1, 0)))),
            ]);
    }

    // A stock the shop lists, with a row of each kind: one it sells, one that sells a bingo
    // card, one that sells nothing, one with two items, the first a quantity of 0 that lasts
    // some days, one paid in league money, and one that sells a bingo card with an item; then
    // a stock for a character of level 51 and up, with a bingo card, and a row no stock lists.
    private static ShopTable Listing() => new(
        [
            new KeyedPlace<StockDef>(1, new ObjectPlace<StockDef>(0, Stock(1,
                new ObjectPlace<StockInst>(1, Row(10, Before<StockDef>(0), first: (520_001, 1, 7), price: 4000)),
                new ObjectPlace<StockInst>(2, Row(11, Before<StockDef>(0), bingoCardId: 7, price: 100)),
                new ObjectPlace<StockInst>(3, Row(12, Before<StockDef>(0))),
                new ObjectPlace<StockInst>(4, Row(13, Before<StockDef>(0), first: (520_002, 0, 30), second: (530_001, 5, 0), currency: 1, price: 900, givenGold: 27_000)),
                new ObjectPlace<StockInst>(5, Row(14, Before<StockDef>(0), first: (520_003, 2, 0), currency: 2, price: 50)),
                new ObjectPlace<StockInst>(6, Row(15, Before<StockDef>(0), first: (520_006, 1, 0), bingoCardId: 8, price: 300))))),
            new KeyedPlace<StockDef>(2, new ObjectPlace<StockDef>(8, Stock(2,
                new ObjectPlace<StockInst>(9, Row(16, Before<StockDef>(8), bingoCardId: 9, price: 700))) with { MinimumLevel = 51 })),
        ],
        [
            new KeyedPlace<StockInst>(10, Before<StockInst>(1)),
            new KeyedPlace<StockInst>(20, new ObjectPlace<StockInst>(7, Row(20, Before<StockDef>(0), first: (520_005, 1, 0), price: 1))),
        ]);

    private static StockDef Stock(uint id, params ObjectPlace<StockInst>[] rows) =>
        new(id, Field18: 10, Field1C: string.Empty, Field20: string.Empty, Field24: string.Empty, MinimumLevel: 1, Field2A: 0, rows);

    private static StockInst Row(
        uint id,
        ObjectPlace<StockDef> stock,
        (uint ItemId, ushort Quantity, ushort Days) first = default,
        (uint ItemId, ushort Quantity, ushort Days) second = default,
        uint bingoCardId = 0,
        byte currency = 0,
        uint price = 0,
        uint givenGold = 0) =>
        new(id, stock, first.ItemId, first.Quantity, first.Days, second.ItemId, second.Quantity, second.Days, bingoCardId,
            givenGold, currency, price, Field30: 0, Field34: string.Empty, Field38: 1);

    private static ObjectPlace<T> Before<T>(ushort objectKey)
        where T : class => new(objectKey, null);

    private static byte[] New(uint recordClass, ushort objectKey) =>
        [.. Encoded.UInt16(0x47AA), .. Encoded.UInt32(recordClass), .. Encoded.UInt16(objectKey)];

    private static byte[] Before(ushort objectKey) => [.. Encoded.UInt16(0x47BB), .. Encoded.UInt16(objectKey)];

    private static byte[] StockFieldsOf(uint id, string field1C, string field20, string field24, byte field2A) =>
        [.. Encoded.UInt32(id), .. Encoded.UInt16(10), .. Encoded.Utf16(field1C), .. Encoded.Utf16(field20), .. Encoded.Utf16(field24), .. Encoded.UInt16(1), field2A];

    // A row's fields after its stock.
    private static byte[] RowFieldsOf(
        (uint ItemId, ushort Quantity, ushort Days) first,
        (uint ItemId, ushort Quantity, ushort Days) second,
        byte currency = 0,
        uint price = 1,
        string field34 = "",
        byte field38 = 1,
        uint field24 = 0) =>
    [
        .. Encoded.UInt32(first.ItemId), .. Encoded.UInt16(first.Quantity), .. Encoded.UInt16(first.Days),
        .. Encoded.UInt32(second.ItemId), .. Encoded.UInt16(second.Quantity), .. Encoded.UInt16(second.Days),
        .. Encoded.UInt32(0), .. Encoded.UInt32(field24), currency, .. Encoded.UInt32(price), 0, .. Encoded.Utf16(field34), field38,
    ];

    // Records of no stocks and one row whose stock holds a row whose stock holds a row, and
    // so on, `levels` objects in all, each the key of its place among them less one. The last
    // names an object written before it, a row the stock that holds it and a stock the first
    // row, in a place `levels` + 1 deep.
    private static byte[] Nested(int levels)
    {
        var records = new List<byte>([.. Encoded.UInt32(0), .. Encoded.UInt32(1), .. Encoded.UInt32(1)]);
        var after = new Stack<byte[]>();
        for (var level = 1; level <= levels; level++)
        {
            var objectKey = (ushort)(level - 1);
            if (level % 2 == 1)
            {
                records.AddRange([.. New(RowClass, objectKey), .. Encoded.UInt32((uint)level)]);
                after.Push(RowFieldsOf((1, 1, 0), (0, 0, 0)));
            }
            else
            {
                records.AddRange([.. New(StockClass, objectKey), .. StockFieldsOf((uint)level, string.Empty, string.Empty, string.Empty, field2A: 0), .. Encoded.UInt32(1)]);
            }
        }

        records.AddRange(levels % 2 == 1 ? Before((ushort)(levels - 2)) : Before(0));
        while (after.TryPop(out var fields))
        {
            records.AddRange(fields);
        }

        return [.. records];
    }

    // A row in the second map whose stock holds a row whose stock holds a row, and so on,
    // `levels` elements deep; or, from the stocks, a stock that holds a row whose stock holds
    // a row, and so on.
    private static byte[] NestedXml(int levels, bool fromStocks = false)
    {
        var xml = new StringBuilder("""<ShopTable compressed="true" scrambleKey="0">""");
        xml.Append(fromStocks ? "<Stocks>" : "<Stocks /><Rows>");
        var closing = new Stack<string>();
        for (var level = 1; level <= levels; level++)
        {
            var isRow = level % 2 == (fromStocks ? 0 : 1);
            xml.Append(isRow ? $"""<Row id="{level}" {RowFields}>""" : $"""<Stock id="{level}" {StockFields}>""");
            closing.Push(isRow ? "</Row>" : "</Stock>");
        }

        while (closing.TryPop(out var end))
        {
            xml.Append(end);
        }

        xml.Append(fromStocks ? "</Stocks><Rows /></ShopTable>" : "</Rows></ShopTable>");
        return Encoding.UTF8.GetBytes(xml.ToString());
    }
}
