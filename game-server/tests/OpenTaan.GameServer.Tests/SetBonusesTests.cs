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

    // An item of every kind from 1 to 50 in every category from 0 to 4; see Wearing.
    private static readonly ItemTable Items = new(
    [
        .. from category in Enumerable.Range(0, 5)
           from type in Enumerable.Range(1, 50)
           select new ItemDefinition(IdOf((ItemCategory)category, type), (ItemType)type, Category: (ItemCategory)category),
        new ItemDefinition(9_999, (ItemType)12),
    ]);

    // Eight bonuses to a set, two more than the client ever gives, numbered by their place.
    private static readonly SetBonuses Eight = new(
    [
        new OptionSetDefinition(ItemCategory.Premium, [.. Enumerable.Range(1, 8).Select(place => new OptionSetBonus((byte)(20 + place), place))]),
        new OptionSetDefinition((ItemCategory)3, [new OptionSetBonus(31, 1)]),
        new OptionSetDefinition(ItemCategory.Normal, [.. Enumerable.Range(1, 8).Select(place => new OptionSetBonus((byte)(10 + place), place))]),
    ],
    Items);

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
        Assert.Equal(new OptionList([new ItemOption(3, -15), new ItemOption(4, 25)]), sets.AbilitiesOf(Wearing(ItemCategory.Normal, 12, 18)));
        Assert.Equal(new OptionList([new ItemOption(3, -35)]), sets.AbilitiesOf(Wearing(ItemCategory.Premium, 12, 18)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void NoFileNamedGivesNothingEvenWithoutTheClientsItems(string? file)
    {
        var sets = SetBonuses.LoadConfigured(ItemsWith(file), _root.FullName, ItemTable.None, out var found, out var problem);

        Assert.Same(SetBonuses.None, sets);
        Assert.Equal((0, null, null), (sets!.Count, found, problem));
        Assert.Equal(OptionList.Empty, sets.AbilitiesOf(Wearing(ItemCategory.Normal, 12, 18)));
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
        var refused = Assert.Throws<ArgumentException>(() => new SetBonuses([new OptionSetDefinition(ItemCategory.Premium, [new OptionSetBonus(4, value)])], Items));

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
            Assert.Equal(new OptionList([new ItemOption(1, 75)]), sets.AbilitiesOf(Wearing(ItemCategory.Premium, 11)));
        }
    }

    [Theory]
    [InlineData(0, "", "")]
    [InlineData(1, "11", "21")]
    [InlineData(2, "11 12", "21 22 23")]
    [InlineData(3, "11 12 13", "21 22 23 24")]
    [InlineData(4, "11 12 13 14", "21 22 23 24 25 26")]
    [InlineData(5, "11 12 13 14 15", "21 22 23 24 25 26")]
    [InlineData(6, "11 12 13 14 15 16", "21 22 23 24 25 26")]
    [InlineData(9, "11 12 13 14 15 16", "21 22 23 24 25 26")]
    public void MorePiecesGiveMoreOfASetAsTheClientCountsThemForEachCategory(int pieces, string normal, string premium)
    {
        var types = Enumerable.Range(10, pieces).ToArray();

        Assert.Equal(normal, TypesOf(Eight.AbilitiesOf(Wearing(ItemCategory.Normal, types))));
        Assert.Equal(premium, TypesOf(Eight.AbilitiesOf(Wearing(ItemCategory.Premium, types))));
    }

    [Fact]
    public void OnlyPiecesOfClothingAndCostumesOfTheTwoCategoriesMakeASet()
    {
        // From the skin to the clothes, and a costume: no necklace, ring, partner or anything not worn.
        var making = Enumerable.Range(1, 50).Where(type => Eight.AbilitiesOf(Wearing(ItemCategory.Normal, type)) != OptionList.Empty);
        Assert.Equal([.. Enumerable.Range(10, 9), 22], making);

        foreach (var category in new[] { 0, 3, 4 })
        {
            Assert.Equal(OptionList.Empty, Eight.AbilitiesOf(Wearing((ItemCategory)category, 10, 11, 12, 13)));
        }

        // An item the table does not have, and one whose category its file does not say.
        Assert.Equal(OptionList.Empty, Eight.AbilitiesOf(new WornEquipment([new WornItem(77, null, null), new WornItem(9_999, null, null)])));
    }

    [Fact]
    public void TheNormalSetComesFirstThenThePremiumOneThenTheItemsOwnAbilitiesInTheOrderOfTheParts()
    {
        var expired = DateTimeOffset.UnixEpoch;
        var ring = new OptionList([new ItemOption(7, 12.5f), new ItemOption(11, 99)]);
        var worn = new WornEquipment(
        [
            .. Wearing(ItemCategory.Premium, 11).Items,
            new WornItem(IdOf(ItemCategory.Normal, 12), new OptionList([new ItemOption(8, 1)]), expired),
            .. Wearing(ItemCategory.Normal, 18).Items,
            new WornItem(IdOf((ItemCategory)3, 25), ring, null),
        ]);

        var abilities = Eight.AbilitiesOf(worn);

        // Clothes that have expired count while they are worn, and of two alike the set's is found first.
        Assert.Equal("11 12 21 8 7 11", TypesOf(abilities));
        Assert.Equal(1, abilities.ValueOf(11));
        Assert.Equal(12.5f, abilities.ValueOf(7));
        Assert.Null(abilities.ValueOf(9));
    }

    public void Dispose() => _root.Delete(recursive: true);

    private static uint IdOf(ItemCategory category, int type) => (uint)((100 * ((int)category + 1)) + type);

    // What a character wears of a category: one item of each of these kinds, with no abilities of its own.
    private static WornEquipment Wearing(ItemCategory category, params int[] types) =>
        new([.. types.Select(type => new WornItem(IdOf(category, type), Options: null, ExpiresAt: null))]);

    private static string TypesOf(OptionList abilities) => string.Join(' ', abilities.Options.Select(option => option.Type));

    private static IConfigurationSection ItemsWith(string? file)
    {
        var json = file is null ? """{ "Items": { } }""" : $$"""{ "Items": { "SetBonusesFile": "{{file}}" } }""";
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return new ConfigurationBuilder().AddJsonStream(stream).Build().GetSection(ItemOptions.Section);
    }
}
