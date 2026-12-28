using System.Text;
using OpenTaan.GameServer.DataSub;
using OpenTaan.Protocol.Data;

namespace OpenTaan.Tests.GameServer;

/// <summary>
/// The commands a host runs on files of the client's data: what each file holds, and a
/// file's table written in another form. Every table and file is invented.
/// </summary>
public sealed class ClientDataCommandTests : IDisposable
{
    private static readonly EnvelopeWrapping Wrapping = new(Compressed: true, ScrambleKey: 0x0BADF00D);

    // A mission of one level, as the client's own file of it lays it out.
    private const string Mission = """
        <?xml version="1.0" encoding="UTF-16" ?>
        <mission><level><index>1</index><baseturn>10</baseturn><playerturn>2</playerturn></level></mission>
        """;

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("client-data-command-");

    public static TheoryData<int> EachTable => [0, 1, 2, 3, 4];

    [Theory]
    [InlineData(true, "identify")]
    [InlineData(true, "convert", "a")]
    [InlineData(false)]
    [InlineData(false, "Identify")]
    [InlineData(false, "--GameServer:Port=2181")]
    [InlineData(false, "--identify")]
    public void TheCommandsAreNamedByTheFirstArgumentAndNothingElseIsOne(bool named, params string[] args)
    {
        Assert.Equal(named, ClientDataCommand.Names(args));
    }

    [Fact]
    public void IdentifySaysWhichTableAndWhichFormEachFileOfAFolderHolds()
    {
        var data = _root.CreateSubdirectory("data");
        Write("data/a", OriginalFile.Write(Drops().ToRecords(), Wrapping));
        Write("data/b", ShopTableXml.Write(Shop(), Wrapping));
        Write("data/c", ItemDefTableJson.Write(Items().ToDefinitions()));
        Write("data/d", OriginalFile.Write([.. Encoded.UInt32(1), .. Encoded.UInt32(7), .. Encoded.UInt16(0x47AA), .. Encoded.UInt32(0x2EF405E9), .. Encoded.UInt16(0)], Wrapping));
        Write("data/e", Damaged(OriginalFile.Write(Items().ToRecords(), Wrapping)));
        Write("data/f", "<Maps />"u8.ToArray());
        Write("data/g", "<Maps>"u8.ToArray());
        Write("data/h", """{ "notes": [] }"""u8.ToArray());
        Write("data/i", "notes"u8.ToArray());
        Write("data/j", OriginalFile.Write(Shop().ToRecords()[..^1], Wrapping));
        _root.CreateSubdirectory("data/k");
        Write("data/l", OriginalFile.Write(Cards().ToRecords(), Wrapping));
        Write("data/m", """{ "maps": [ { "mapId": 901, "places": [ { "x": 120, "y": 640 } ] } ] }"""u8.ToArray());

        Write("data/n", [0xFF, 0xFE, .. Encoding.Unicode.GetBytes(Mission)]);
        Write("data/o", "<mission><level /></mission>"u8.ToArray());
        Write("data/p", OriginalFile.Write(ItemOptions().ToRecords(), Wrapping));
        Write("data/q", OptionTableJson.Write(ItemOptions().ToDefinitions()));

        var (code, output, error) = Run("identify", "data");

        string[] expected =
        [
            $"{Path.Combine(data.FullName, "a")}: the client's own file of the client's item drop table",
            $"{Path.Combine(data.FullName, "b")}: XML of the client's shop table",
            $"{Path.Combine(data.FullName, "c")}: JSON of what the server uses of the client's item table",
            $"{Path.Combine(data.FullName, "d")}: the client's own file of no table this server reads",
            $"{Path.Combine(data.FullName, "e")}: the client's own file, refused: its envelope cannot be opened: it is damaged, or its checksum does not match its records",
            $"{Path.Combine(data.FullName, "f")}: XML of no table this server reads: its root is Maps",
            $"{Path.Combine(data.FullName, "g")}: XML, refused: it is not well-formed XML: ",
            $"{Path.Combine(data.FullName, "h")}: JSON of no table this server reads",
            $"{Path.Combine(data.FullName, "i")}: it is not the client's own file, nor XML, nor JSON",
            $"{Path.Combine(data.FullName, "j")}: the client's own file, refused: its records cannot be read as the client's shop table: ",
            $"{Path.Combine(data.FullName, "l")}: the client's own file of the client's bingo card table",
            $"{Path.Combine(data.FullName, "m")}: JSON of the places where characters start on the client's maps",
            $"{Path.Combine(data.FullName, "n")}: XML of a mission of 1 level, the client's own file of it",
            $"{Path.Combine(data.FullName, "o")}: XML, refused: line 1: level has no index",
            $"{Path.Combine(data.FullName, "p")}: the client's own file of the client's item option table",
            $"{Path.Combine(data.FullName, "q")}: JSON of what the server uses of the client's item option table",
        ];
        var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal((ClientDataCommand.Done, string.Empty, expected.Length), (code, error, lines.Length));
        Assert.All(expected.Zip(lines), pair => Assert.StartsWith(pair.First, pair.Second, StringComparison.Ordinal));
    }

    [Fact]
    public void IdentifyNamesAFileAsWellAsAFolderAndRefusesAPathThatIsNotThere()
    {
        Write("shop", OriginalFile.Write(Shop().ToRecords(), Wrapping));

        var (code, output, error) = Run("identify", "shop", "missing");

        Assert.Equal(ClientDataCommand.Refused, code);
        Assert.Equal($"{Path.Combine(_root.FullName, "shop")}: the client's own file of the client's shop table\n", output);
        Assert.Equal("missing: there is no such file or folder\n", error);
    }

    [Theory]
    [MemberData(nameof(EachTable))]
    public void ConvertWritesTheClientsOwnFileAsXmlAndTheXmlBackWithTheSameRecordsAndWrapping(int table)
    {
        var (name, records, _) = Table(table);
        Write("own", OriginalFile.Write(records, Wrapping));

        var toXml = Run("convert", "own", "table.xml", "--to", "xml");
        var back = Run("convert", "table.xml", "rebuilt", "--to", "original");

        var xml = Path.Combine(_root.FullName, "table.xml");
        var rebuilt = Path.Combine(_root.FullName, "rebuilt");
        Assert.Equal((ClientDataCommand.Done, $"{xml}: XML of {name}, from {Path.Combine(_root.FullName, "own")}\n", string.Empty), toXml);
        Assert.Equal((ClientDataCommand.Done, $"{rebuilt}: the client's own file of {name}, from {xml}\n", string.Empty), back);
        Assert.Equal(ClientDataFormat.Xml, ClientDataFile.FormatOf(File.ReadAllBytes(xml)));
        Assert.Null(OriginalFile.TryRead(File.ReadAllBytes(rebuilt), out var rebuiltRecords, out var wrapping));
        Assert.Equal(records, rebuiltRecords);
        Assert.Equal(Wrapping, wrapping);
    }

    [Theory]
    [MemberData(nameof(EachTable))]
    public void ConvertWritesTheOwnFileOrItsXmlAsTheJsonOfWhatTheServerUses(int table)
    {
        var (name, records, json) = Table(table);
        Write("own", OriginalFile.Write(records, Wrapping));
        Run("convert", "own", "table.xml", "--to", "xml");

        var fromOwn = Run("convert", "own", "own.json", "--to", "JSON");
        var fromXml = Run("convert", "table.xml", "xml.json", "--to", "json");

        Assert.Equal(ClientDataCommand.Done, fromOwn.Code);
        Assert.Equal(ClientDataCommand.Done, fromXml.Code);
        Assert.StartsWith($"{Path.Combine(_root.FullName, "own.json")}: JSON of what the server uses of {name}, from ", fromOwn.Output, StringComparison.Ordinal);
        Assert.Equal(json, File.ReadAllBytes(Path.Combine(_root.FullName, "own.json")));
        Assert.Equal(json, File.ReadAllBytes(Path.Combine(_root.FullName, "xml.json")));
    }

    [Fact]
    public void ConvertRefusesJsonAFileInTheFormAskedAndAFileOfNoTableTheServerReads()
    {
        Write("items.json", ItemDefTableJson.Write(Items().ToDefinitions()));
        Write("shop.xml", ShopTableXml.Write(Shop(), Wrapping));
        Write("other", "notes"u8.ToArray());
        Write("mission.xml", [0xFF, 0xFE, .. Encoding.Unicode.GetBytes(Mission)]);

        Assert.Equal(
            (ClientDataCommand.Refused, "mission.xml is not converted: it is a mission, which the server reads as it is and converts to no other form\n"),
            Refusal(Run("convert", "mission.xml", "mission.json", "--to", "json")));
        Assert.Equal(
            (ClientDataCommand.Refused, "items.json is not converted: it is JSON, which holds only what the server uses, so it converts to no other form\n"),
            Refusal(Run("convert", "items.json", "items.xml", "--to", "xml")));
        Assert.Equal((ClientDataCommand.Refused, "items.json is not converted: it is JSON already\n"), Refusal(Run("convert", "items.json", "copy.json", "--to", "json")));
        Assert.Equal((ClientDataCommand.Refused, "shop.xml is not converted: it is XML already\n"), Refusal(Run("convert", "shop.xml", "copy.xml", "--to", "xml")));
        Assert.Equal(
            (ClientDataCommand.Refused, "other is not converted: it is not the client's own file, nor XML, nor JSON\n"),
            Refusal(Run("convert", "other", "other.xml", "--to", "xml")));
        Assert.Equal(["items.json", "mission.xml", "other", "shop.xml"], _root.EnumerateFiles().Select(file => file.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void ConvertNeverWritesOverAFileAndNeedsTheInputAndTheFolderItWritesIn()
    {
        Write("shop", OriginalFile.Write(Shop().ToRecords(), Wrapping));
        Write("taken.xml", "mine"u8.ToArray());
        var taken = Path.Combine(_root.FullName, "taken.xml");

        Assert.Equal(
            (ClientDataCommand.Refused, $"shop is not converted: {taken} is there already, and a conversion never writes over a file\n"),
            Refusal(Run("convert", "shop", "taken.xml", "--to", "xml")));
        Assert.Equal((ClientDataCommand.Refused, "shop is not converted: the output is the file itself\n"), Refusal(Run("convert", "shop", "shop", "--to", "xml")));
        Assert.Equal((ClientDataCommand.Refused, "missing is not converted: there is no such file\n"), Refusal(Run("convert", "missing", "out.xml", "--to", "xml")));
        Assert.Equal(
            (ClientDataCommand.Refused, "shop is not converted: there is no folder nowhere to write it in\n"),
            Refusal(Run("convert", "shop", "nowhere/shop.xml", "--to", "xml")));
        Assert.Equal("mine", File.ReadAllText(taken));
    }

    [Fact]
    public void ConvertRefusesJsonOfAnAbilityWhoseValueIsNoNumberAndWritesNothing()
    {
        var group = new ItemOptionGroupDef([new ItemOptionGroupEntry(7, 0, uint.MaxValue)]);
        var items = new ItemDefTable([new ItemEntry(590_001, 0, Item(590_001, null) with { OptionGroups = [new ObjectPlace<ItemOptionGroupDef>(1, group)] })]);
        Write("own", OriginalFile.Write(items.ToRecords(), Wrapping));

        var (code, error) = Refusal(Run("convert", "own", "own.json", "--to", "json"));

        Assert.Equal(ClientDataCommand.Refused, code);
        Assert.Contains("an ability of the item 590001 has a value that is not a number", error, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_root.FullName, "own.json")));
    }

    [Fact]
    public void ConvertRefusesTheJsonOfASetWhoseValueIsNoNumber()
    {
        Write("own", OriginalFile.Write(ItemOptions(float.NaN).ToRecords(), Wrapping));

        var (code, _, error) = Run("convert", "own", "sets.json", "--to", "json");

        Assert.Equal(ClientDataCommand.Refused, code);
        Assert.Contains("a bonus of the set of category 1 has a value that is not a number", error, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_root.FullName, "sets.json")));
    }

    [Fact]
    public void ConvertRefusesATreePlainXmlCannotHoldAndWritesNothing()
    {
        var table = new ItemDefTable([new ItemEntry(7, 0, Item(7, new TreePlace(0, new DataNode("a b", string.Empty, [], []))))]);
        Write("items", OriginalFile.Write(table.ToRecords(), Wrapping));

        Assert.Equal(
            (ClientDataCommand.Refused, "items is not converted: The tree of the item 7 is not one plain XML can hold as it is: the tag \"a b\" is no XML name.\n"),
            Refusal(Run("convert", "items", "items.xml", "--to", "xml")));
        Assert.False(File.Exists(Path.Combine(_root.FullName, "items.xml")));
    }

    [Theory]
    [InlineData("identify")]
    [InlineData("convert")]
    [InlineData("convert", "a", "b")]
    [InlineData("convert", "a", "--to", "xml")]
    [InlineData("convert", "a", "b", "c", "--to", "xml")]
    [InlineData("convert", "a", "b", "--to", "yaml")]
    [InlineData("convert", "a", "b", "--to")]
    [InlineData("convert", "a", "b", "--to", "xml", "--to", "json")]
    [InlineData("convert", "a", "-b", "--to", "xml")]
    public void ACommandNotGivenAsItsUsageSaysShowsTheUsage(params string[] args)
    {
        var (code, output, error) = Run(args);

        Assert.Equal((ClientDataCommand.Misused, string.Empty), (code, output));
        Assert.Contains(ClientDataCommand.Usage, error, StringComparison.Ordinal);
    }

    public void Dispose() => _root.Delete(recursive: true);

    private static (int Code, string Error) Refusal((int Code, string Output, string Error) run)
    {
        Assert.Equal(string.Empty, run.Output);
        return (run.Code, run.Error);
    }

    private static byte[] Damaged(byte[] file)
    {
        file[^1] ^= 0xFF;
        return file;
    }

    private static ItemDropTable Drops() => new(
        [new GameItemDef(Key: 2561, ObjectKey: 0, ItemId: 2561, Field0A: 3, Field0C: 2, Field10: 599, Field14: "damage", Field18: 7, Field1C: 9)],
        [new ItemDropRow(ItemId: 2561, MinQuality: 0, MaxQuality: 100, WeightAtMin: 10, WeightAtMax: 20)]);

    private static ShopTable Shop() => new(
        [
            new KeyedPlace<StockDef>(7000, new ObjectPlace<StockDef>(0, new StockDef(7000, 10, "Rose", "rose", "A rose", 1, 0,
            [
                new ObjectPlace<StockInst>(1, new StockInst(7001, new ObjectPlace<StockDef>(0, null), 520_001, 1, 7, 0, 0, 0, BingoCardId: 0, GivenGold: 0, Currency: 0, Price: 1500, Field30: 0, Field34: string.Empty, Field38: 1)),
            ]))),
        ],
        [new KeyedPlace<StockInst>(7001, new ObjectPlace<StockInst>(1, null))]);

    private static BingoCardTable Cards() => new(
        [new BingoCardDef(7, 0, 7, "Ring", 1, 3, 1, "ring", 0, [], [new BingoCellDef(1, 0, 0, 5, 530_001, 1)], [new BingoRewardDef(2, 1, 540_001, 1, 1, 0, 0, 0, 0, 0x5451FFFF)])]);

    private static OptionTable ItemOptions(float value = -15) => new(
        [new ItemOptionDef(7, 0, 7, "Reach for an item box %+3.f", 0, 5, 25), new ItemOptionDef(8, 3, 8, "Reach for an item box as a ghost %+3.f", 0, 5, 25)],
        [],
        [new OptionSetDef(1, 1, [new OptionSetAbility(2, 3, 0, value)])]);

    private static ItemDefTable Items() => new([new ItemEntry(590_001, 0, Item(590_001, null))]);

    private static ItemDef Item(uint id, TreePlace? tree) => new(
        Id: id,
        Name: "Rename card",
        Field10: 0,
        Type: (ushort)ItemType.Rename,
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
        OptionGroups: [],
        Tree: tree);

    // A table's name, records, and the JSON of what the server uses of it.
    private static (string Name, byte[] Records, byte[] Json) Table(int table)
    {
        switch (table)
        {
            case 0:
                return ("the client's item drop table", Drops().ToRecords(), ItemDropTableJson.Write(Drops().Drops));
            case 1:
                Assert.Null(Shop().TryGetListedRows(out var rows));
                return ("the client's shop table", Shop().ToRecords(), ShopTableJson.Write(rows));
            case 2:
                Assert.Null(Cards().TryGetDefinitions(out var cards));
                return ("the client's bingo card table", Cards().ToRecords(), BingoCardTableJson.Write(cards));
            case 3:
                return ("the client's item option table", ItemOptions().ToRecords(), OptionTableJson.Write(ItemOptions().ToDefinitions()));
            default:
                return ("the client's item table", Items().ToRecords(), ItemDefTableJson.Write(Items().ToDefinitions()));
        }
    }

    private void Write(string path, byte[] file) => File.WriteAllBytes(Path.Combine(_root.FullName, path), file);

    // Runs a command whose relative paths are the test's folder's.
    private (int Code, string Output, string Error) Run(params string[] args)
    {
        using var output = new StringWriter { NewLine = "\n" };
        using var error = new StringWriter { NewLine = "\n" };
        var code = ClientDataCommand.Run(args, output, error, path =>
        {
            var full = Path.IsPathRooted(path) ? path : Path.Combine(_root.FullName, path);
            return File.Exists(full) || Directory.Exists(full) ? full : null;
        });
        return (code, output.ToString(), error.ToString());
    }
}
