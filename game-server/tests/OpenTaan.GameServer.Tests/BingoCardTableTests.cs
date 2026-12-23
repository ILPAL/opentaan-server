using System.Text;
using OpenTaan.GameServer.DataSub;
using OpenTaan.Protocol.Data;
using BingoRewardKind = OpenTaan.Protocol.Bingo.BingoRewardKind;

namespace OpenTaan.Tests.GameServer;

/// <summary>
/// The client's bingo card table in each of its forms: its records, the client's own file of
/// them, their XML and the JSON of what the server uses. Every record is invented.
/// </summary>
public sealed class BingoCardTableTests
{
    // The time the client's table gives a reward that never expires: the last day it can count, at 23:59.
    private const uint NoExpiry = 0x5451FFFF;

    private static readonly EnvelopeWrapping Wrapping = new(Compressed: true, ScrambleKey: 0x0BADF00D);

    // One card with one of each part, whose keys are the ones the client's table gives.
    private static readonly BingoCardTable Small = new(
    [
        new BingoCardDef(
            Key: 70, ObjectKey: 0, Id: 70, Title: "Ring", Field10: 1, GridSize: 3, RequiredLines: 1, Texture: "ring", Field18: 0,
            Items: [new BingoItemDef(ObjectKey: 1, Id: 5, ItemId: 530_001, Quantity: 1, Text: "a")],
            Cells: [new BingoCellDef(ObjectKey: 2, Position: 0, Kind: 0, ObjectiveId: 5, MaterialItemId: 530_001, Required: 1)],
            Rewards: [new BingoRewardDef(ObjectKey: 3, Kind: 1, ItemIdOrAmount: 540_001, Weight: 80, Quantity: 2, Variant1: 3, Variant2: 4, Variant3: 5, Days: 30, Expires: NoExpiry)]),
    ]);

    // Fields at their edges, keys the client's table would not give, and lists that are empty.
    private static readonly BingoCardTable Varied = new(
    [
        .. Small.Cards,
        new BingoCardDef(
            Key: 7, ObjectKey: 9, Id: 71, Title: "line\r\nbreak\ttab & <\"quotes\"> Nhẫn", Field10: byte.MaxValue, GridSize: byte.MaxValue, RequiredLines: 0, Texture: string.Empty, Field18: 2,
            Items: [],
            Cells: [new BingoCellDef(ObjectKey: 5, Position: byte.MaxValue, Kind: byte.MaxValue, ObjectiveId: uint.MaxValue, MaterialItemId: 0, Required: 0)],
            Rewards: [new BingoRewardDef(ObjectKey: 40, Kind: 9, ItemIdOrAmount: uint.MaxValue, Weight: uint.MaxValue, Quantity: 0, Variant1: uint.MaxValue, Variant2: 0, Variant3: 0, Days: ushort.MaxValue, Expires: uint.MaxValue)]),
        new BingoCardDef(Key: 72, ObjectKey: 7, Id: 72, Title: string.Empty, Field10: 0, GridSize: 0, RequiredLines: 0, Texture: string.Empty, Field18: 0, Items: [], Cells: [], Rewards: []),
    ]);

    // The small table, field by field, as the client reads it.
    private static readonly byte[] SmallRecords =
    [
        .. Encoded.UInt32(1),
        .. Encoded.UInt32(70), .. Header("BingoCardDef", 0),
        .. Encoded.UInt32(70), .. Encoded.Utf16("Ring"), 1, 3, 1, .. Encoded.Utf16("ring"), 0,
        .. Encoded.UInt32(1), .. Header("BingoItemDef", 1),
        .. Encoded.UInt32(5), .. Encoded.UInt32(530_001), .. Encoded.UInt16(1), .. Encoded.Utf16("a"),
        .. Encoded.UInt32(1), .. Header("BingoCellDef", 2),
        0, 0, .. Encoded.UInt32(5), .. Encoded.UInt32(530_001), 1,
        .. Encoded.UInt32(1), .. Header("BingoRewardDef", 3),
        1, .. Encoded.UInt32(540_001), .. Encoded.UInt32(80), .. Encoded.UInt32(2),
        .. Encoded.UInt32(3), .. Encoded.UInt32(4), .. Encoded.UInt32(5), .. Encoded.UInt16(30), .. Encoded.UInt32(NoExpiry),
    ];

    [Fact]
    public void TheRecordsAreTheCardsFieldByFieldAsTheClientReadsThem()
    {
        Assert.Equal(SmallRecords, Small.ToRecords());

        Assert.Null(BingoCardTable.TryRead(SmallRecords, out var table));
        var card = Assert.Single(table.Cards);
        Assert.Equal((70u, "Ring", (byte)3, (byte)1, "ring"), (card.Id, card.Title, card.GridSize, card.RequiredLines, card.Texture));
        Assert.Equal(Small.Cards[0].Items, card.Items);
        Assert.Equal(Small.Cards[0].Cells, card.Cells);
        Assert.Equal(Small.Cards[0].Rewards, card.Rewards);
    }

    [Fact]
    public void ATableReadsBackFromItsRecordsToTheSameRecords()
    {
        var records = Varied.ToRecords();

        Assert.Null(BingoCardTable.TryRead(records, out var table));
        Assert.Equal(records, table.ToRecords());
        Assert.Equal(3, table.Cards.Count);
    }

    [Fact]
    public void RecordsThatEndEarlyAnywhereOrGoOnAreRefused()
    {
        for (var length = 0; length < SmallRecords.Length; length++)
        {
            Assert.NotNull(BingoCardTable.TryRead(SmallRecords.AsSpan(0, length), out var table));
            Assert.Empty(table.Cards);
        }

        Assert.Contains("bytes follow their last record", BingoCardTable.TryRead([.. SmallRecords, 0], out _), StringComparison.Ordinal);
    }

    [Fact]
    public void APartOfAnotherClassIsRefused()
    {
        byte[] records = [.. SmallRecords];
        var cell = records.AsSpan().IndexOf(Header("BingoCellDef", 2));
        Header("BingoItemDef", 2).CopyTo(records, cell);

        Assert.Contains("is of a class the table does not hold there", BingoCardTable.TryRead(records, out _), StringComparison.Ordinal);
    }

    [Fact]
    public void EachTablesRecordsAreRefusedAsAnotherNamingTheTableTheyHold()
    {
        Assert.Equal("it holds the client's bingo card table, not the client's shop table", ShopTable.TryRead(SmallRecords, out _));

        var drops = new ItemDropTable([new GameItemDef(1, 0, 1, 0, 0, 0, string.Empty, 0, 0)], []);
        Assert.Equal("it holds the client's item drop table, not the client's bingo card table", BingoCardTable.TryRead(drops.ToRecords(), out _));
    }

    [Fact]
    public void TheXmlConvertsBackToTheSameRecordsAndTheSameWrapping()
    {
        var xml = BingoCardTableXml.Write(Varied, Wrapping);

        Assert.Null(BingoCardTableXml.TryRead(xml, out var table, out var wrapping));
        Assert.Equal(Varied.ToRecords(), table.ToRecords());
        Assert.Equal(Wrapping, wrapping);
    }

    [Fact]
    public void TheXmlHasEveryFieldAndLeavesOutOnlyTheKeysTheClientsTableWouldGive()
    {
        string[] expected =
        [
            """<BingoCardTable compressed="true" scrambleKey="0x0BADF00D">""",
            """  <Cards>""",
            """    <Card id="70" title="Ring" field10="1" gridSize="3" requiredLines="1" texture="ring" field18="0">""",
            """      <Items>""",
            """        <Item id="5" itemId="530001" quantity="1" text="a" />""",
            """      </Items>""",
            """      <Cells>""",
            """        <Cell position="0" kind="0" objectiveId="5" materialItemId="530001" required="1" />""",
            """      </Cells>""",
            """      <Rewards>""",
            """        <Reward kind="1" itemIdOrAmount="540001" weight="80" quantity="2" variant1="3" variant2="4" variant3="5" days="30" expires="0x5451FFFF" />""",
            """      </Rewards>""",
            """    </Card>""",
            """  </Cards>""",
            """</BingoCardTable>""",
        ];

        Assert.Equal(expected, Encoding.UTF8.GetString(BingoCardTableXml.Write(Small, Wrapping)).Split('\n')[2..]);

        var varied = Encoding.UTF8.GetString(BingoCardTableXml.Write(Varied, Wrapping));
        Assert.Contains("""<Card key="7" objectKey="9" id="71" """, varied, StringComparison.Ordinal);
        Assert.Contains("""<Reward objectKey="40" kind="9" """, varied, StringComparison.Ordinal);
        Assert.DoesNotContain("""objectKey="5" """, varied, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<BingoCardTable compressed=\"true\" scrambleKey=\"0\" />", "holds Cards, and nothing else")]
    [InlineData("<Cards compressed=\"true\" scrambleKey=\"0\" />", "the root is Cards, not BingoCardTable")]
    [InlineData("gridSize=\"3\"", "gridSize=\"256\"", "gridSize is 256, which is no number its field holds")]
    [InlineData("gridSize=\"3\" ", "", "Card has no gridSize")]
    [InlineData("gridSize=\"3\"", "gridSize=\"3\" size=\"3\"", "Card has size, which it does not take")]
    [InlineData("<Cell ", "<Item ", "Cells holds Item, where it holds only Cell")]
    [InlineData("weight=\"80\" ", "", "Reward has no weight")]
    [InlineData("<Items>", "<Items count=\"1\">", "Items has count, which it does not take")]
    public void XmlThatIsNotTheTableIsRefusedSayingWhy(string first, string second, string? expected = null)
    {
        var xml = expected is null
            ? first
            : Encoding.UTF8.GetString(BingoCardTableXml.Write(Small, Wrapping)).Replace(first, second, StringComparison.Ordinal);

        Assert.Contains(expected ?? second, BingoCardTableXml.TryRead(Encoding.UTF8.GetBytes(xml), out var table, out _), StringComparison.Ordinal);
        Assert.Empty(table.Cards);
    }

    [Fact]
    public void TheServerUsesACardsKeyItsCellsAndItsRewards()
    {
        Assert.Null(CardWith(NoExpiry, days: 30).TryGetDefinitions(out var cards));

        var card = Assert.Single(cards);
        Assert.Equal((7u, (byte)3, (byte)1), (card.CardId, card.GridSize, card.RequiredLines));
        Assert.Equal([new BingoCellDefinition(4, BingoCellKind.Ring, 5, 540_001, 1)], card.Cells);
        Assert.Equal([new BingoRewardDefinition(BingoRewardKind.Item, 540_002, 80, 1, 3, 4, 5, Days: 30)], card.Rewards);
    }

    [Theory]
    [InlineData(NoExpiry, null)]
    [InlineData(0x0000FFFFu, null)]
    [InlineData(uint.MaxValue, null)]
    [InlineData(0x54519BA2u, "2009-01-31T23:59:00")]
    public void ARewardExpiresAtItsTimeUnlessItIsOnTheLastDayTheClientCounts(uint packed, string? expected)
    {
        Assert.Null(CardWith(packed, days: 0).TryGetDefinitions(out var cards));

        var reward = cards[0].Rewards[0];
        Assert.Null(reward.Days);
        Assert.Equal(expected is null ? null : DateTime.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), reward.Expires);
    }

    [Fact]
    public void ARewardWhoseTimeOfDayIsPastTheEndOfItsDayIsRefusedByTheServerAlone()
    {
        var table = CardWith(0xFFFF9BA2, days: 0);

        Assert.Null(BingoCardTable.TryRead(table.ToRecords(), out _));
        Assert.Contains("card 7", table.TryGetDefinitions(out var cards), StringComparison.Ordinal);
        Assert.Empty(cards);
    }

    [Fact]
    public void TheJsonHoldsWhatTheServerUsesAlone()
    {
        const string Expected = """
            {
              "cards": [
                {
                  "cardId": 7,
                  "gridSize": 3,
                  "requiredLines": 1,
                  "cells": [
                    {
                      "position": 4,
                      "kind": "Ring",
                      "objectiveId": 5,
                      "materialItemId": 540001,
                      "required": 1
                    }
                  ],
                  "rewards": [
                    {
                      "kind": "Item",
                      "itemIdOrAmount": 540002,
                      "weight": 80,
                      "quantity": 1,
                      "variant1": 3,
                      "variant2": 4,
                      "variant3": 5,
                      "days": 30
                    }
                  ]
                }
              ]
            }
            """;
        Assert.Null(CardWith(NoExpiry, days: 30).TryGetDefinitions(out var cards));

        var json = BingoCardTableJson.Write(cards);

        Assert.Equal(Expected, Encoding.UTF8.GetString(json));
        Assert.Null(BingoCardTableJson.TryRead(json, out var read));
        Assert.Equal(json, BingoCardTableJson.Write(read));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("""{ "rows": [] }""")]
    [InlineData("""{ "cards": [ null ] }""")]
    [InlineData("""{ "cards": [ { "cardId": 1, "gridSize": 3, "requiredLines": 1, "cells": [ null ], "rewards": [] } ] }""")]
    [InlineData("""{ "cards": [ { "cardId": 1, "gridSize": 3, "requiredLines": 1, "cells": [], "rewards": [ null ] } ] }""")]
    [InlineData("""{ "cards": [ { "cardId": 1, "gridSize": 3, "requiredLines": 1, "cells": [] } ] }""")]
    [InlineData("""{ "cards": [ { "cardId": 1, "gridSize": 3, "requiredLines": 1, "cells": [], "rewards": [], "title": "Ring" } ] }""")]
    public void JsonThatIsNotTheCardsIsRefused(string json)
    {
        Assert.NotNull(BingoCardTableJson.TryRead(Encoding.UTF8.GetBytes(json), out var cards));
        Assert.Empty(cards);
    }

    [Fact]
    public void TheSameTableInEveryFormatGivesTheSameCards()
    {
        var table = CardWith(0x54519BA2, days: 0);
        Assert.Null(table.TryGetDefinitions(out var expected));
        byte[][] files = [OriginalFile.Write(table.ToRecords(), Wrapping), BingoCardTableXml.Write(table, Wrapping), BingoCardTableJson.Write(expected)];

        foreach (var file in files)
        {
            Assert.Null(BingoCardTable.TryReadDefinitions(file, out var cards));
            Assert.Equal(BingoCardTableJson.Write(expected), BingoCardTableJson.Write(cards));
        }

        Assert.Equal("it is not the client's own file, nor XML, nor JSON", BingoCardTable.TryReadDefinitions("cards"u8, out _));
    }

    // A card filed under another key than its id, with one ring cell and one reward.
    private static BingoCardTable CardWith(uint expires, ushort days) => new(
    [
        new BingoCardDef(
            Key: 7, ObjectKey: 0, Id: 70, Title: "Ring", Field10: 1, GridSize: 3, RequiredLines: 1, Texture: "ring", Field18: 0,
            Items: [],
            Cells: [new BingoCellDef(ObjectKey: 1, Position: 4, Kind: 2, ObjectiveId: 5, MaterialItemId: 540_001, Required: 1)],
            Rewards: [new BingoRewardDef(ObjectKey: 2, Kind: 1, ItemIdOrAmount: 540_002, Weight: 80, Quantity: 1, Variant1: 3, Variant2: 4, Variant3: 5, Days: days, Expires: expires)]),
    ]);

    private static byte[] Header(string wireClass, ushort objectKey) =>
        [.. Encoded.UInt16(0x47AA), .. Encoded.UInt32(OpenTaan.Protocol.RegistryIds.Of(wireClass)), .. Encoded.UInt16(objectKey)];
}
