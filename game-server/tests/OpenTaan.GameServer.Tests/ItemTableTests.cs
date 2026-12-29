using System.Text;
using Microsoft.Extensions.Configuration;
using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Inventories;
using OpenTaan.Protocol.Data;

namespace OpenTaan.Tests.GameServer;

/// <summary>The table of the client's items, and reading it from the file a setting names, in any form. Every item and file is invented.</summary>
public sealed class ItemTableTests : IDisposable
{
    private const string ValidFile = """
        {
          "items": [
            { "itemId": 510001, "type": 12 },
            { "itemId": 590001, "type": 40 },
            { "itemId": 530001, "type": 28 }
          ]
        }
        """;

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("items-");

    [Fact]
    public void ANamedFileGivesItsItemsAndCanBeInAFolderAboveTheContentRoot()
    {
        // As when the server is started from its build output rather than its project.
        var contentRoot = _root.CreateSubdirectory(Path.Combine("src", "bin", "Debug"));
        var data = _root.CreateSubdirectory("client-data");
        File.WriteAllText(Path.Combine(data.FullName, "items.json"), ValidFile);

        var items = ItemTable.LoadConfigured(ItemsWith("client-data/items.json"), contentRoot.FullName, out var found, out var problem);

        Assert.Null(problem);
        Assert.Equal(Path.Combine(data.FullName, "items.json"), found);
        Assert.Equal(3, items!.Count);
        Assert.Equal(new ItemDefinition(590_001, ItemType.Rename), items.Find(590_001));
        Assert.Equal(new ItemDefinition(510_001, (ItemType)12), items.Find(510_001));
        Assert.Null(items.Find(590_002));
        Assert.Null(items.Find(0));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void NoFileNamedKnowsNoItem(string? file)
    {
        var items = ItemTable.LoadConfigured(ItemsWith(file), _root.FullName, out var found, out var problem);

        Assert.Same(ItemTable.None, items);
        Assert.Equal((0, null, null), (items!.Count, found, problem));
        Assert.Null(items.Find(590_001));
    }

    [Fact]
    public void AFileNotThereIsRefusedNamingTheSettingAndWhereItWasLookedFor()
    {
        Assert.Null(ItemTable.LoadConfigured(ItemsWith("missing.json"), _root.FullName, out _, out var problem));
        Assert.Contains("Items:DefinitionsFile", problem, StringComparison.Ordinal);
        Assert.Contains("missing.json", problem, StringComparison.Ordinal);
        Assert.Contains(_root.FullName, problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("""{ "items": [] }""")]
    [InlineData("""{ "item": [ { "itemId": 1, "type": 12 } ] }""")]
    [InlineData("""{ "items": [ { "itemId": 0, "type": 12 } ] }""")]
    [InlineData("""{ "items": [ { "itemId": -1, "type": 12 } ] }""")]
    [InlineData("""{ "items": [ { "itemId": 1 } ] }""")]
    [InlineData("""{ "items": [ { "type": 12 } ] }""")]
    [InlineData("""{ "items": [ { "itemId": 1, "type": 65536 } ] }""")]
    [InlineData("""{ "items": [ { "itemId": 1, "type": "Rename" } ] }""")]
    [InlineData("""{ "items": [ { "itemId": 1, "type": 12, "name": "Hat" } ] }""")]
    [InlineData("""{ "items": [ { "itemId": 1, "type": 12 }, { "itemId": 1, "type": 40 } ] }""")]
    [InlineData("""{ "items": [ { "itemId": 1, "type": 12, "category": 256 } ] }""")]
    [InlineData("""{ "items": [ null ] }""")]
    [InlineData("""{ "items": [ { "itemId": 1, "type": 25, "optionGroups": [ null ] } ] }""")]
    [InlineData("""{ "items": [ { "itemId": 1, "type": 25, "optionGroups": [ [ null ] ] } ] }""")]
    [InlineData("""{ "items": [ { "itemId": 1, "type": 25, "optionGroups": [ [ { "type": 7, "from": 5 } ] ] } ] }""")]
    [InlineData("""{ "items": [ { "itemId": 1, "type": 25, "optionGroups": [ [ { "type": 256, "from": 5, "to": 6 } ] ] } ] }""")]
    public void AFileThatIsNoTableOfItemsIsRefusedNamingIt(string contents)
    {
        var path = Path.Combine(_root.FullName, "items.json");
        File.WriteAllText(path, contents);

        Assert.Null(ItemTable.LoadConfigured(ItemsWith("items.json"), _root.FullName, out _, out var problem));
        Assert.Contains(path, problem, StringComparison.Ordinal);
    }

    [Fact]
    public void TheClientsOwnFileOfTheTableOrItsXmlGivesTheItemsUnderTheKeysTheClientFindsThemBy()
    {
        var records = new ItemDefTable(
        [
            new ItemEntry(590_001, 0, Item(590_001, ItemType.Rename)),
            new ItemEntry(7, 1, new ItemDefPart(Item(510_001, (ItemType)12) with { Field10 = 2 }, 1, 0, 0, 0)),
        ]);
        var wrapping = new EnvelopeWrapping(Compressed: true, ScrambleKey: 0x0BADF00D);
        File.WriteAllBytes(Path.Combine(_root.FullName, "items"), OriginalFile.Write(records.ToRecords(), wrapping));
        File.WriteAllBytes(Path.Combine(_root.FullName, "items.xml"), ItemDefTableXml.Write(records, wrapping));

        foreach (var file in new[] { "items", "items.xml" })
        {
            var items = ItemTable.LoadConfigured(ItemsWith(file), _root.FullName, out _, out var problem);

            Assert.Null(problem);
            Assert.Equal(2, items!.Count);
            Assert.Equal(new ItemDefinition(590_001, ItemType.Rename, Category: 0), items.Find(590_001));
            Assert.Equal(new ItemDefinition(7, (ItemType)12, Category: ItemCategory.Premium), items.Find(7));
            Assert.Null(items.Find(510_001));
            Assert.True(items.KnowsCategories);
        }
    }

    [Theory]
    [InlineData(ValidFile, false)]
    [InlineData("""{ "items": [ { "itemId": 1, "type": 12 }, { "itemId": 2, "type": 28, "category": 0 } ] }""", true)]
    public void JsonConvertedBeforeTheServerUsedTheCategoriesIsReadAndSaysNone(string contents, bool known)
    {
        File.WriteAllText(Path.Combine(_root.FullName, "items.json"), contents);

        var items = ItemTable.LoadConfigured(ItemsWith("items.json"), _root.FullName, out _, out var problem);

        Assert.Null(problem);
        Assert.Equal(known, items!.KnowsCategories);
    }

    [Fact]
    public void EachKindOfItemIsWornAsOnePartAloneOrNotAtAll()
    {
        // The kinds 10 to 18 and 20 to 26, by the part the client wears each as.
        var parts = new Dictionary<int, byte>
        {
            [10] = 0, [11] = 1, [12] = 2, [13] = 3, [14] = 4, [15] = 5, [16] = 6, [17] = 7, [18] = 8,
            [20] = 9, [21] = 10, [22] = 11, [23] = 12, [24] = 13, [25] = 14, [26] = 15,
        };
        var items = new ItemTable([.. Enumerable.Range(1, 60).Select(type => new ItemDefinition((uint)type, (ItemType)type)), new ItemDefinition(99, (ItemType)ushort.MaxValue)]);

        foreach (var type in Enumerable.Range(1, 60).Append(99).Append(100))
        {
            var worn = Enumerable.Range(0, byte.MaxValue + 1).Where(part => items.IsWornAs((uint)type, (byte)part)).ToArray();

            Assert.Equal(parts.TryGetValue(type, out var expected) ? [expected] : [], worn);
        }
    }

    [Fact]
    public void AServerThatKnowsNoItemsTakesTheClientsWordForThePart()
    {
        Assert.All(Enumerable.Range(0, 16), part => Assert.True(ItemTable.None.IsWornAs(510_001, (byte)part)));
    }

    [Fact]
    public void AnItemsAbilitiesComeWithItInEveryFormatAlsoFromAGroupWrittenInAnItemBeforeIt()
    {
        ItemOptionGroupEntry Entry(byte type, float from, float to) =>
            new(type, BitConverter.SingleToUInt32Bits(from), BitConverter.SingleToUInt32Bits(to));
        var shared = new ObjectPlace<ItemOptionGroupDef>(10, new ItemOptionGroupDef([Entry(7, 5, 25), Entry(9, -5, -12.5f)]));
        var empty = new ObjectPlace<ItemOptionGroupDef>(11, new ItemOptionGroupDef([]));
        var records = new ItemDefTable(
        [
            new ItemEntry(1, 0, Item(1, (ItemType)23) with { OptionGroups = [shared] }),
            new ItemEntry(2, 1, Item(2, (ItemType)25) with { OptionGroups = [shared with { Written = null }, empty] }),
            new ItemEntry(3, 2, Item(3, (ItemType)25)),
        ]);
        var wrapping = new EnvelopeWrapping(Compressed: true, ScrambleKey: 0x0BADF00D);
        byte[][] files =
        [
            OriginalFile.Write(records.ToRecords(), wrapping),
            ItemDefTableXml.Write(records, wrapping),
            ItemDefTableJson.Write(records.ToDefinitions()),
        ];

        foreach (var file in files)
        {
            Assert.Null(ItemDefTable.TryReadDefinitions(file, out var items));
            Assert.Equal([[new OptionRange(7, 5, 25), new OptionRange(9, -5, -12.5f)]], items[0].OptionGroups);
            Assert.Equal([[new OptionRange(7, 5, 25), new OptionRange(9, -5, -12.5f)], []], items[1].OptionGroups);
            Assert.Null(items[2].OptionGroups);
        }
    }

    [Fact]
    public void AnItemForSoulPointsComesWithHowManyInEveryFormatAndNoOtherItemWithAny()
    {
        var records = new ItemDefTable(
        [
            new ItemEntry(1, 0, Item(1, ItemType.SoulPoints) with { SoulPoints = 600 }),
            new ItemEntry(2, 1, Item(2, ItemType.Rename) with { SoulPoints = 70 }),
        ]);
        var wrapping = new EnvelopeWrapping(Compressed: true, ScrambleKey: 0x0BADF00D);
        byte[][] files =
        [
            OriginalFile.Write(records.ToRecords(), wrapping),
            ItemDefTableXml.Write(records, wrapping),
            ItemDefTableJson.Write(records.ToDefinitions()),
        ];

        foreach (var file in files)
        {
            Assert.Null(ItemDefTable.TryReadDefinitions(file, out var items));
            Assert.Equal([600u, null], items.Select(item => item.SoulPoints));
            Assert.True(new ItemTable(items).KnowsSoulPoints);
        }

        Assert.DoesNotContain("70", Encoding.UTF8.GetString(files[2]), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ValidFile, true)]
    [InlineData("""{ "items": [ { "itemId": 1, "type": 41, "soulPoints": 600 }, { "itemId": 2, "type": 40 } ] }""", true)]
    [InlineData("""{ "items": [ { "itemId": 1, "type": 41, "soulPoints": 600 }, { "itemId": 2, "type": 41 } ] }""", false)]
    public void JsonConvertedBeforeTheServerUsedSoulPointsIsReadAndDoesNotSayHowMany(string contents, bool known)
    {
        File.WriteAllText(Path.Combine(_root.FullName, "items.json"), contents);

        var items = ItemTable.LoadConfigured(ItemsWith("items.json"), _root.FullName, out _, out var problem);

        Assert.Null(problem);
        Assert.Equal(known, items!.KnowsSoulPoints);
    }

    [Theory]
    [InlineData(float.NaN, 5)]
    [InlineData(5, float.PositiveInfinity)]
    public void AnAbilityWhoseValueIsNoNumberIsRefused(float from, float to)
    {
        var refused = Assert.Throws<ArgumentException>(() => new ItemTable([new ItemDefinition(9, (ItemType)25, [[new OptionRange(7, from, to)]])]));

        Assert.Contains("the item 9", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheClientsOwnFileOfAnotherTableIsRefusedNamingTheTableItHolds()
    {
        // A shop table whose first stock starts: the client's stock class, by the checksum of its name.
        var path = Path.Combine(_root.FullName, "shop");
        byte[] records = [.. Encoded.UInt32(1), .. Encoded.UInt32(101), .. Encoded.UInt16(0x47AA), .. Encoded.UInt32(0x0DF50313), .. Encoded.UInt16(0)];
        File.WriteAllBytes(path, OriginalFile.Write(records, default));

        Assert.Null(ItemTable.LoadConfigured(ItemsWith("shop"), _root.FullName, out _, out var problem));
        Assert.Equal($"The client's items in {path} cannot be used: it holds the client's shop table, not the client's item table", problem);
    }

    public void Dispose() => _root.Delete(recursive: true);

    private static ItemDef Item(uint id, ItemType type) => new(
        Id: id,
        Name: string.Empty,
        Field10: 0,
        Type: (ushort)type,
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
        Tree: null);

    private static IConfigurationSection ItemsWith(string? file)
    {
        var json = file is null ? """{ "Items": { } }""" : $$"""{ "Items": { "DefinitionsFile": "{{file}}" } }""";
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return new ConfigurationBuilder().AddJsonStream(stream).Build().GetSection(ItemOptions.Section);
    }
}
