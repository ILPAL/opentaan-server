using System.Text;
using OpenTaan.GameServer.DataSub;
using OpenTaan.Protocol.Data;

namespace OpenTaan.Tests.GameServer;

/// <summary>
/// The client's item option table in each of its forms: its records, the client's own file of
/// them, their XML and the JSON of what the server uses. Every record is invented.
/// </summary>
public sealed class OptionTableTests
{
    private static readonly EnvelopeWrapping Wrapping = new(Compressed: true, ScrambleKey: 0x0BADF00D);

    // One of each part, whose keys are the ones the client's table gives.
    private static readonly OptionTable Small = new(
        [new ItemOptionDef(Key: 7, ObjectKey: 0, Type: 7, Text: "Reach %+3.f", Decimals: 0, RangeMin: 5, RangeMax: 25)],
        [new OptionGroupEntry(Key: 300, ObjectKey: 1, new ItemOptionGroupDef([Entry(13, 0.01f, 0.03f)]))],
        [new OptionSetDef(Key: 1, ObjectKey: 2, [new OptionSetAbility(ObjectKey: 3, Type: 3, Field09: 0, Value: -15), new OptionSetAbility(ObjectKey: 4, Type: 6, Field09: 1, Value: 2.5f)])]);

    // Fields at their edges, keys the client's table would not give, and lists that are empty.
    private static readonly OptionTable Varied = new(
        [
            .. Small.Options,
            new ItemOptionDef(Key: 9, ObjectKey: 8, Type: 70, Text: "line\r\nbreak\ttab & <\"quotes\"> Nhẫn", Decimals: byte.MaxValue, RangeMin: float.MaxValue, RangeMax: -0f),
            new ItemOptionDef(Key: 0, ObjectKey: 2, Type: 0, Text: string.Empty, Decimals: 2, RangeMin: float.NegativeInfinity, RangeMax: float.Epsilon),
        ],
        [
            new OptionGroupEntry(Key: uint.MaxValue, ObjectKey: 3, new ItemOptionGroupDef([])),
            new OptionGroupEntry(Key: 0, ObjectKey: 40, new ItemOptionGroupDef([Entry(255, float.MinValue, float.NaN), Entry(1, 0.1f, 1e-7f)])),
        ],
        [
            new OptionSetDef(Key: 200, ObjectKey: 5, []),
            new OptionSetDef(Key: 2, ObjectKey: 41, [new OptionSetAbility(ObjectKey: 42, Type: 255, Field09: byte.MaxValue, Value: float.PositiveInfinity)]),
        ]);

    // The small table, field by field, as the client reads it.
    private static readonly byte[] SmallRecords =
    [
        .. Encoded.UInt32(1),
        7, .. Header("ItemOptionDef", 0), 7, .. Encoded.Utf16("Reach %+3.f"), 0, .. Single(5), .. Single(25),
        .. Encoded.UInt32(1),
        .. Encoded.UInt32(300), .. Header("ItemOptionGroupDef", 1), .. Encoded.UInt32(1), 13, .. Single(0.01f), .. Single(0.03f),
        .. Encoded.UInt32(1),
        1, .. Header("OptionList", 2), .. Encoded.UInt32(2),
        .. Header("IoAbility", 3), 3, 0, .. Single(-15),
        .. Header("IoAbility", 4), 6, 1, .. Single(2.5f),
    ];

    [Fact]
    public void TheRecordsAreTheThreeMapsFieldByFieldAsTheClientReadsThem()
    {
        Assert.Equal(SmallRecords, Small.ToRecords());

        Assert.Null(OptionTable.TryRead(SmallRecords, out var table));
        Assert.Equal(Small.Options, table.Options);
        var group = Assert.Single(table.Groups);
        Assert.Equal((300u, (ushort)1), (group.Key, group.ObjectKey));
        Assert.Equal(Small.Groups[0].Group.Entries, group.Group.Entries);
        var set = Assert.Single(table.Sets);
        Assert.Equal(((byte)1, (ushort)2), (set.Key, set.ObjectKey));
        Assert.Equal(Small.Sets[0].Abilities, set.Abilities);
    }

    [Fact]
    public void ATableReadsBackFromItsRecordsToTheSameRecords()
    {
        var records = Varied.ToRecords();

        Assert.Null(OptionTable.TryRead(records, out var table));
        Assert.Equal(records, table.ToRecords());
        Assert.Equal((3, 2, 2), (table.Options.Count, table.Groups.Count, table.Sets.Count));
    }

    [Fact]
    public void RecordsThatEndEarlyAnywhereOrGoOnAreRefused()
    {
        for (var length = 0; length < SmallRecords.Length; length++)
        {
            Assert.NotNull(OptionTable.TryRead(SmallRecords.AsSpan(0, length), out var table));
            Assert.Empty(table.Options);
        }

        Assert.Contains("bytes follow their last record", OptionTable.TryRead([.. SmallRecords, 0], out _), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ItemOptionGroupDef", 1)]
    [InlineData("OptionList", 2)]
    [InlineData("IoAbility", 4)]
    public void APartOfAnotherClassIsRefused(string wireClass, ushort objectKey)
    {
        byte[] records = [.. SmallRecords];
        var part = records.AsSpan().IndexOf(Header(wireClass, objectKey));
        Header("IoBonus", objectKey).CopyTo(records, part);

        Assert.Contains("is of a class the table does not hold there", OptionTable.TryRead(records, out _), StringComparison.Ordinal);
    }

    [Fact]
    public void EachTablesRecordsAreRefusedAsAnotherNamingTheTableTheyHold()
    {
        Assert.Equal("it holds the client's item option table, not the client's item table", ItemDefTable.TryRead(SmallRecords, out _));

        var drops = new ItemDropTable([new GameItemDef(1, 0, 1, 0, 0, 0, string.Empty, 0, 0)], []);
        Assert.Equal("it holds the client's item drop table, not the client's item option table", OptionTable.TryRead(drops.ToRecords(), out _));
    }

    [Fact]
    public void TheXmlConvertsBackToTheSameRecordsAndTheSameWrapping()
    {
        var xml = OptionTableXml.Write(Varied, Wrapping);

        Assert.Null(OptionTableXml.TryRead(xml, out var table, out var wrapping));
        Assert.Equal(Varied.ToRecords(), table.ToRecords());
        Assert.Equal(Wrapping, wrapping);
    }

    [Fact]
    public void TheXmlHasEveryFieldAndLeavesOutOnlyTheKeysTheClientsTableWouldGive()
    {
        string[] expected =
        [
            """<OptionTable compressed="true" scrambleKey="0x0BADF00D">""",
            """  <Options>""",
            """    <Option type="7" text="Reach %+3.f" decimals="0" rangeMin="5" rangeMax="25" />""",
            """  </Options>""",
            """  <Groups>""",
            """    <Group key="300">""",
            """      <Entry type="13" from="0.01" to="0.03" />""",
            """    </Group>""",
            """  </Groups>""",
            """  <Sets>""",
            """    <Set key="1">""",
            """      <Ability type="3" field09="0" value="-15" />""",
            """      <Ability type="6" field09="1" value="2.5" />""",
            """    </Set>""",
            """  </Sets>""",
            """</OptionTable>""",
        ];

        Assert.Equal(expected, Encoding.UTF8.GetString(OptionTableXml.Write(Small, Wrapping)).Split('\n')[2..]);

        var varied = Encoding.UTF8.GetString(OptionTableXml.Write(Varied, Wrapping));
        Assert.Contains("""<Option key="9" objectKey="8" type="70" """, varied, StringComparison.Ordinal);
        Assert.Contains("""rangeMin="3.4028235E+38" rangeMax="-0" """, varied, StringComparison.Ordinal);
        Assert.Contains("""<Option type="0" text="" decimals="2" rangeMin="0xFF800000" rangeMax="1E-45" />""", varied, StringComparison.Ordinal);
        Assert.Contains("""<Group key="4294967295" />""", varied, StringComparison.Ordinal);
        Assert.Contains("""<Set key="2" objectKey="41">""", varied, StringComparison.Ordinal);
        Assert.Contains("""<Ability objectKey="42" type="255" field09="255" value="0x7F800000" />""", varied, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<OptionTable compressed=\"true\" scrambleKey=\"0\" />", "holds Options and then Groups and then Sets, and nothing else")]
    [InlineData("<Options compressed=\"true\" scrambleKey=\"0\" />", "the root is Options, not OptionTable")]
    [InlineData("decimals=\"0\" ", "", "Option has no decimals")]
    [InlineData("<Option type=\"7\"", "<Option type=\"256\"", "type is 256, which is no number its field holds")]
    [InlineData("value=\"2.5\"", "value=\"2,5\"", "value is 2,5, which is no number its field holds")]
    [InlineData("value=\"2.5\"", "value=\"NaN\"", "value is NaN, which is no number its field holds")]
    [InlineData("value=\"2.5\"", "value=\"1E+39\"", "value is 1E+39, which is no number its field holds")]
    [InlineData("value=\"2.5\"", "value=\"0x123456789\"", "value is 0x123456789, which is no number its field holds")]
    [InlineData("value=\"2.5\"", "value=\"2.5\" name=\"attack\"", "Ability has name, which it does not take")]
    [InlineData("<Set key=\"1\">", "<Set>", "Set has no key")]
    [InlineData("<Set key=\"1\">", "<Set key=\"1\" name=\"normal\">", "Set has name, which it does not take")]
    [InlineData("<Group key=\"300\">", "<Group key=\"300\" name=\"weak\">", "Group has name, which it does not take")]
    [InlineData("<Entry type=\"13\" from=\"0.01\" to=\"0.03\" />", "<Ability />", "Group holds Ability, where it holds only Entry")]
    [InlineData("to=\"0.03\" />", "to=\"0.03\"><Entry /></Entry>", "Entry holds Entry, where it holds nothing")]
    public void XmlThatIsNotTheTableIsRefusedSayingWhy(string first, string second, string? expected = null)
    {
        var xml = expected is null
            ? first
            : Encoding.UTF8.GetString(OptionTableXml.Write(Small, Wrapping)).Replace(first, second, StringComparison.Ordinal);

        Assert.Contains(expected ?? second, OptionTableXml.TryRead(Encoding.UTF8.GetBytes(xml), out var table, out _), StringComparison.Ordinal);
        Assert.Empty(table.Options);
    }

    [Fact]
    public void AnXmlNumberWithAFractionMayBeItsBitsInHexadecimal()
    {
        var xml = Encoding.UTF8.GetString(OptionTableXml.Write(Small, Wrapping)).Replace("value=\"2.5\"", "value=\"0x40200000\"", StringComparison.Ordinal);

        Assert.Null(OptionTableXml.TryRead(Encoding.UTF8.GetBytes(xml), out var table, out _));
        Assert.Equal(SmallRecords, table.ToRecords());
    }

    [Fact]
    public void TheJsonHoldsWhatTheServerUsesAlone()
    {
        const string Expected = """
            {
              "sets": [
                {
                  "category": 1,
                  "bonuses": [
                    {
                      "type": 3,
                      "value": -15
                    },
                    {
                      "type": 6,
                      "value": 2.5
                    }
                  ]
                }
              ]
            }
            """;

        var json = OptionTableJson.Write(Small.ToDefinitions());

        Assert.Equal(Expected, Encoding.UTF8.GetString(json));
        Assert.Null(OptionTableJson.TryRead(json, out var read));
        Assert.Equal(json, OptionTableJson.Write(read));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("""{ "cards": [] }""")]
    [InlineData("""{ "sets": [ null ] }""")]
    [InlineData("""{ "sets": [ { "category": 1 } ] }""")]
    [InlineData("""{ "sets": [ { "bonuses": [] } ] }""")]
    [InlineData("""{ "sets": [ { "category": 256, "bonuses": [] } ] }""")]
    [InlineData("""{ "sets": [ { "category": 1, "bonuses": [ null ] } ] }""")]
    [InlineData("""{ "sets": [ { "category": 1, "bonuses": [ { "type": 3 } ] } ] }""")]
    [InlineData("""{ "sets": [ { "category": 1, "bonuses": [ { "type": 3, "value": -15, "pieces": 1 } ] } ] }""")]
    public void JsonThatIsNotTheSetsIsRefused(string json)
    {
        Assert.NotNull(OptionTableJson.TryRead(Encoding.UTF8.GetBytes(json), out var sets));
        Assert.Empty(sets);
    }

    [Fact]
    public void TheSameTableInEveryFormatGivesTheSameSets()
    {
        var expected = OptionTableJson.Write(Small.ToDefinitions());
        byte[][] files = [OriginalFile.Write(SmallRecords, Wrapping), OptionTableXml.Write(Small, Wrapping), expected];

        foreach (var file in files)
        {
            Assert.Null(OptionTable.TryReadDefinitions(file, out var sets));
            Assert.Equal(expected, OptionTableJson.Write(sets));
        }

        Assert.Equal("it is not the client's own file, nor XML, nor JSON", OptionTable.TryReadDefinitions("sets"u8, out _));
    }

    private static ItemOptionGroupEntry Entry(byte type, float from, float to) =>
        new(type, BitConverter.SingleToUInt32Bits(from), BitConverter.SingleToUInt32Bits(to));

    private static byte[] Single(float value) => Encoded.UInt32(BitConverter.SingleToUInt32Bits(value));

    private static byte[] Header(string wireClass, ushort objectKey) =>
        [.. Encoded.UInt16(0x47AA), .. Encoded.UInt32(OpenTaan.Protocol.RegistryIds.Of(wireClass)), .. Encoded.UInt16(objectKey)];
}
