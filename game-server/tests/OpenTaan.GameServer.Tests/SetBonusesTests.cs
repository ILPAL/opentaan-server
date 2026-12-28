using System.Text;
using Microsoft.Extensions.Configuration;
using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Inventories;
using OpenTaan.Protocol.Data;
using OpenTaan.Protocol.Items;

namespace OpenTaan.Tests.GameServer;

/// <summary>What the sets of clothes give, and reading it from the file a setting names. Every set and file is invented.</summary>
public sealed class SetBonusesTests : IDisposable
{
    private const string ValidFile = """
        {
          "sets": [
            { "category": 1, "bonuses": [ { "type": 3, "value": -15 }, { "type": 4, "value": 25 } ] },
            { "category": 2, "bonuses": [ { "type": 3, "value": -35 } ] }
          ]
        }
        """;

    private static readonly ItemTable Items = new([new ItemDefinition(510_001, (ItemType)12, Category: ItemCategory.Normal)]);

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("sets-");

    [Fact]
    public void ANamedFileGivesWhatEachCategorysSetGivesInTheFilesOrderAndCanBeInAFolderAboveTheContentRoot()
    {
        var contentRoot = _root.CreateSubdirectory(Path.Combine("src", "bin", "Debug"));
        var data = _root.CreateSubdirectory("client-data");
        File.WriteAllText(Path.Combine(data.FullName, "sets.json"), ValidFile);

        var sets = SetBonuses.LoadConfigured(ItemsWith("client-data/sets.json"), contentRoot.FullName, Items, out var found, out var problem);

        Assert.Null(problem);
        Assert.Equal(Path.Combine(data.FullName, "sets.json"), found);
        Assert.Equal(2, sets!.Count);
        Assert.Equal(new OptionList([new ItemOption(3, -15), new ItemOption(4, 25)]), sets.Find(ItemCategory.Normal));
        Assert.Equal(new OptionList([new ItemOption(3, -35)]), sets.Find(ItemCategory.Premium));
        Assert.Null(sets.Find((ItemCategory)3));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void NoFileNamedGivesNothingEvenWithoutTheClientsItems(string? file)
    {
        var sets = SetBonuses.LoadConfigured(ItemsWith(file), _root.FullName, ItemTable.None, out var found, out var problem);

        Assert.Same(SetBonuses.None, sets);
        Assert.Equal((0, null, null), (sets!.Count, found, problem));
        Assert.Null(sets.Find(ItemCategory.Normal));
    }

    [Fact]
    public void AFileNamedWithoutTheClientsItemsIsRefusedNamingBothSettings()
    {
        File.WriteAllText(Path.Combine(_root.FullName, "sets.json"), ValidFile);

        Assert.Null(SetBonuses.LoadConfigured(ItemsWith("sets.json"), _root.FullName, ItemTable.None, out _, out var problem));
        Assert.Contains("Items:SetBonusesFile needs Items:DefinitionsFile too", problem, StringComparison.Ordinal);
    }

    [Fact]
    public void AFileNotThereIsRefusedNamingTheSettingAndWhereItWasLookedFor()
    {
        Assert.Null(SetBonuses.LoadConfigured(ItemsWith("missing.json"), _root.FullName, Items, out _, out var problem));
        Assert.Contains("Items:SetBonusesFile names missing.json", problem, StringComparison.Ordinal);
        Assert.Contains(_root.FullName, problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("not json", "it is not the client's own file, nor XML, nor JSON")]
    [InlineData("""{ "sets": [] }""", "must hold at least one set")]
    [InlineData("""{ "sets": [ { "category": 2, "bonuses": [] }, { "category": 2, "bonuses": [] } ] }""", "Two sets are of category 2")]
    public void AFileThatIsNoTableOfSetsIsRefusedNamingIt(string contents, string expected)
    {
        var path = Path.Combine(_root.FullName, "sets.json");
        File.WriteAllText(path, contents);

        Assert.Null(SetBonuses.LoadConfigured(ItemsWith("sets.json"), _root.FullName, Items, out _, out var problem));
        Assert.StartsWith($"The set bonuses in {path} cannot be used: ", problem, StringComparison.Ordinal);
        Assert.Contains(expected, problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.NegativeInfinity)]
    public void ABonusWhoseValueIsNoNumberIsRefused(float value)
    {
        var refused = Assert.Throws<ArgumentException>(() => new SetBonuses([new OptionSetDefinition(ItemCategory.Premium, [new OptionSetBonus(4, value)])]));

        Assert.Contains("the set of category 2", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheClientsOwnFileOfTheTableOrItsXmlGivesItsSetsUnderTheKeysTheClientFindsThemBy()
    {
        var table = new OptionTable([], [], [new OptionSetDef(Key: 2, ObjectKey: 0, [new OptionSetAbility(ObjectKey: 1, Type: 1, Field09: 0, Value: 75)])]);
        var wrapping = new EnvelopeWrapping(Compressed: true, ScrambleKey: 0x0BADF00D);
        File.WriteAllBytes(Path.Combine(_root.FullName, "options"), OriginalFile.Write(table.ToRecords(), wrapping));
        File.WriteAllBytes(Path.Combine(_root.FullName, "options.xml"), OptionTableXml.Write(table, wrapping));

        foreach (var file in new[] { "options", "options.xml" })
        {
            var sets = SetBonuses.LoadConfigured(ItemsWith(file), _root.FullName, Items, out _, out var problem);

            Assert.Null(problem);
            Assert.Equal(1, sets!.Count);
            Assert.Equal(new OptionList([new ItemOption(1, 75)]), sets.Find(ItemCategory.Premium));
        }
    }

    public void Dispose() => _root.Delete(recursive: true);

    private static IConfigurationSection ItemsWith(string? file)
    {
        var json = file is null ? """{ "Items": { } }""" : $$"""{ "Items": { "SetBonusesFile": "{{file}}" } }""";
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return new ConfigurationBuilder().AddJsonStream(stream).Build().GetSection(ItemOptions.Section);
    }
}
