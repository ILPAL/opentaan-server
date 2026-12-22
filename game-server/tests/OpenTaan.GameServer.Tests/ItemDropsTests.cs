using System.Text;
using Microsoft.Extensions.Configuration;
using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Matches;
using OpenTaan.Protocol.Data;

namespace OpenTaan.Tests.GameServer;

/// <summary>
/// The item pool for boxes and bonuses, the even draw among its IDs, and reading it from
/// inline settings or a table file. Every item and file is invented.
/// </summary>
public sealed class ItemDropsTests : IDisposable
{
    private const string Setting = "Matches:ItemDropsFile";

    private const string ValidFile = """
        {
          "drops": [
            { "itemId": 2561, "minQuality": 0, "maxQuality": 100, "weightAtMin": 10, "weightAtMax": 20 },
            { "itemId": 2562, "minQuality": 40, "maxQuality": 100, "weightAtMin": 1, "weightAtMax": 5 }
          ]
        }
        """;

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("item-drops-");

    [Fact]
    public void TheItemsAreTheRowsItemsEachOnceInTheOrderTheRowsHaveThem()
    {
        var drops = new ItemDrops([Row(0x0A02), Row(0x0A01), Row(0x0A02), Row(0x0A03)]);

        Assert.Equal([0x0A02, 0x0A01, 0x0A03], drops.Items);
        Assert.True(drops.Gives(0x0A03));
        Assert.False(drops.Gives(0x0A04));
    }

    [Fact]
    public void ADrawTakesAnyItemAsLikelyAsAnotherWhateverTheRowsWeigh()
    {
        var drops = new ItemDrops([Row(0x0A01, weight: 1), Row(0x0A02, weight: 1000), Row(0x0A03, weight: 1)]);
        var chance = new ScriptedChance(seed: 0);
        foreach (var draw in new[] { 2, 0, 1 })
        {
            chance.Draws.Enqueue(draw);
        }

        Assert.Equal([0x0A03, 0x0A01, 0x0A02], new[] { drops.Draw(chance), drops.Draw(chance), drops.Draw(chance) });
        Assert.Equal([3, 3, 3], chance.DrawnAmong);
    }

    [Fact]
    public void ATableWithNoRowsOrWithARowNamingNoItemIsRefused()
    {
        Assert.Throws<ArgumentException>(() => new ItemDrops([]));
        Assert.Throws<ArgumentException>(() => new ItemDrops([Row(0x0A01), Row(ItemDrops.NoItem)]));
    }

    [Fact]
    public void ASuppliedTableFileTakesPriorityAndCanBeInAFolderAboveTheContentRoot()
    {
        // As when the server is started from its build output rather than its project.
        var contentRoot = _root.CreateSubdirectory(Path.Combine("src", "bin", "Debug"));
        var data = _root.CreateSubdirectory("client-data");
        File.WriteAllText(Path.Combine(data.FullName, "item-drops.json"), ValidFile);
        var matches = MatchesWith("""{ "Matches": { "ItemBoxItemIds": [5], "ItemDropsFile": "client-data/item-drops.json" } }""");

        var drops = ItemDrops.LoadConfigured(matches, contentRoot.FullName, out var found, out var problem);

        Assert.Null(problem);
        Assert.Equal(Path.Combine(data.FullName, "item-drops.json"), found);
        Assert.Equal([2561, 2562], drops!.Items);
    }

    [Fact]
    public void InlineIdsSupplyThePoolInOrderWithOneEntryPerId()
    {
        var matches = MatchesWith("""{ "Matches": { "ItemBoxItemIds": [2562, 2561, 2562, 2563] } }""");
        var chance = new ScriptedChance(seed: 0);
        chance.Draws.Enqueue(1);

        var drops = ItemDrops.LoadConfigured(matches, _root.FullName, out var found, out var problem);

        Assert.Null(problem);
        Assert.Null(found);
        Assert.Equal([2562, 2561, 2563], drops!.Items);
        Assert.Equal((ushort)2561, drops.Draw(chance));
        Assert.Equal(3, Assert.Single(chance.DrawnAmong));
    }

    [Theory]
    [InlineData("""{ "Matches": { "ItemBoxItemIds": [] } }""")]
    [InlineData("""{ "Matches": { "ItemBoxItemIds": [2561, 0] } }""")]
    [InlineData("""{ "Matches": { "ItemBoxItemIds": [2561, 65536] } }""")]
    [InlineData("""{ "Matches": { "ItemBoxItemIds": [2561, "invalid"] } }""")]
    public void InvalidInlineIdsAreRefusedNamingTheSetting(string json)
    {
        Assert.Null(ItemDrops.LoadConfigured(MatchesWith(json), _root.FullName, out _, out var problem));
        Assert.Contains("Matches:ItemBoxItemIds", problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void NoFileNamedIsRefusedNamingTheSetting(string? file)
    {
        Assert.Null(ItemDrops.Load(file, _root.FullName, out _, out var problem));
        Assert.Contains(Setting, problem, StringComparison.Ordinal);
    }

    [Fact]
    public void AFileNotThereIsRefusedNamingItAndWhereItWasLookedFor()
    {
        Assert.Null(ItemDrops.Load("missing.json", _root.FullName, out _, out var problem));
        Assert.Contains("missing.json", problem, StringComparison.Ordinal);
        Assert.Contains(_root.FullName, problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("""{ "drops": [] }""")]
    [InlineData("""{ "drops": [ { "itemId": 0, "minQuality": 0, "maxQuality": 100, "weightAtMin": 1, "weightAtMax": 1 } ] }""")]
    [InlineData("""{ "drops": [ { "itemId": 2561, "minQuality": 0, "maxQuality": 100, "weightAtMin": 1 } ] }""")]
    [InlineData("""{ "drops": [ { "itemId": 2561, "minQuality": 0, "maxQuality": 100, "weightAtMin": 1, "weightAtMax": 1, "wieght": 1 } ] }""")]
    [InlineData("""{ "rows": [ { "itemId": 2561, "minQuality": 0, "maxQuality": 100, "weightAtMin": 1, "weightAtMax": 1 } ] }""")]
    public void AFileThatIsNoTableOfItemsIsRefusedNamingIt(string contents)
    {
        var path = Path.Combine(_root.FullName, "item-drops.json");
        File.WriteAllText(path, contents);

        Assert.Null(ItemDrops.Load("item-drops.json", _root.FullName, out _, out var problem));
        Assert.Contains(path, problem, StringComparison.Ordinal);
    }

    [Fact]
    public void TheClientsOwnFileAndItsXmlServeAsItsJsonDoes()
    {
        var table = new ItemDropTable(
            [new GameItemDef(Key: 2561, ObjectKey: 0, ItemId: 2561, Field0A: 3, Field0C: 2, Field10: 599, Field14: "damage", Field18: 0, Field1C: 0)],
            [Row(2562), Row(2561), Row(2562)]);
        var wrapping = new EnvelopeWrapping(Compressed: true, ScrambleKey: 0x0BADF00D);
        File.WriteAllBytes(Path.Combine(_root.FullName, "own"), OriginalFile.Write(table.ToRecords(), wrapping));
        File.WriteAllBytes(Path.Combine(_root.FullName, "table.xml"), ItemDropTableXml.Write(table, wrapping));
        File.WriteAllBytes(Path.Combine(_root.FullName, "rows.json"), ItemDropTableJson.Write(table.Drops));

        foreach (var file in new[] { "own", "table.xml", "rows.json" })
        {
            var drops = ItemDrops.Load(file, _root.FullName, out var found, out var problem);

            Assert.Null(problem);
            Assert.Equal(Path.Combine(_root.FullName, file), found);
            Assert.Equal([2562, 2561], drops!.Items);
        }
    }

    [Fact]
    public void AFileWhoseFormatIsNotItsNamesIsReadByItsContent()
    {
        File.WriteAllText(Path.Combine(_root.FullName, "item-drops.xml"), ValidFile);

        Assert.Equal([2561, 2562], ItemDrops.Load("item-drops.xml", _root.FullName, out _, out _)!.Items);
    }

    [Fact]
    public void AFileLargerThanAnyTableIsRefusedUnread()
    {
        var path = Path.Combine(_root.FullName, "item-drops.json");
        using (var file = File.Create(path))
        {
            file.SetLength(ClientDataFile.MaximumSize + 1L);
        }

        Assert.Null(ItemDrops.Load("item-drops.json", _root.FullName, out _, out var problem));
        Assert.Equal($"The item drop table in {path} cannot be used: it is larger than {ClientDataFile.MaximumSize} bytes", problem);
    }

    [Fact]
    public void TheClientsOwnFileOfAnotherTableIsRefusedSayingSo()
    {
        // Its first record files under a 32-bit key, as other tables of the client do.
        byte[] records = [.. Encoded.UInt32(1), .. Encoded.UInt32(2561), .. Encoded.UInt16(0x47AA), .. Encoded.UInt32(0x12345678), .. Encoded.UInt16(0)];
        var path = Path.Combine(_root.FullName, "item-drops");
        File.WriteAllBytes(path, OriginalFile.Write(records, default));

        Assert.Null(ItemDrops.Load("item-drops", _root.FullName, out _, out var problem));
        Assert.Equal($"The item drop table in {path} cannot be used: it does not hold the client's item drop table: its first record is not one of the table's item definitions", problem);
    }

    public void Dispose() => _root.Delete(recursive: true);

    private static IConfigurationSection MatchesWith(string json)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return new ConfigurationBuilder().AddJsonStream(stream).Build().GetSection(MatchOptions.Section);
    }

    private static ItemDropRow Row(ushort item, int weight = 1) => new(item, MinQuality: 0, MaxQuality: 100, weight, weight);
}
