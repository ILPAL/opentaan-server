using System.Text;
using Microsoft.Extensions.Configuration;
using OpenTaan.GameServer.Inventories;

namespace OpenTaan.Tests.GameServer;

/// <summary>The table of the client's items, and reading it from the file a setting names. Every item and file is invented.</summary>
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
    public void AFileThatIsNoTableOfItemsIsRefusedNamingIt(string contents)
    {
        var path = Path.Combine(_root.FullName, "items.json");
        File.WriteAllText(path, contents);

        Assert.Null(ItemTable.LoadConfigured(ItemsWith("items.json"), _root.FullName, out _, out var problem));
        Assert.Contains(path, problem, StringComparison.Ordinal);
    }

    public void Dispose() => _root.Delete(recursive: true);

    private static IConfigurationSection ItemsWith(string? file)
    {
        var json = file is null ? """{ "Items": { } }""" : $$"""{ "Items": { "DefinitionsFile": "{{file}}" } }""";
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return new ConfigurationBuilder().AddJsonStream(stream).Build().GetSection(ItemOptions.Section);
    }
}
