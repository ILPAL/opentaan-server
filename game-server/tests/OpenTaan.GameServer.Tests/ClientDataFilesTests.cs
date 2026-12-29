using OpenTaan.GameServer.Bingo;
using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Inventories;
using OpenTaan.GameServer.Shop;
using OpenTaan.GameServer.Matches;
using OpenTaan.Protocol.Data;
using OpenTaan.Protocol.Items;

namespace OpenTaan.Tests.GameServer;

/// <summary>
/// The client's own data files, where a copy of them is at hand: each table the server reads
/// is found among them by its content alone, converts to XML and back byte for byte, and
/// serves the server the same in every format.
/// </summary>
/// <remarks>
/// <c>OPENTAAN_TEST_CLIENT_DATA</c> names a folder holding a copy of the client's data files,
/// under any names. Without one the tests skip, in CI too: the files are the client's, never
/// in the repository, so nothing there could supply them.
/// </remarks>
public sealed class ClientDataFilesTests : IDisposable
{
    private const string FolderVariable = "OPENTAAN_TEST_CLIENT_DATA";

    private readonly DirectoryInfo _converted = Directory.CreateTempSubdirectory("client-data-");

    [Fact]
    public void TheItemDropTableIsFoundByItsContentAndConvertsToXmlAndBackByteForByte()
    {
        var (_, records, wrapping, table) = Assert.Single(OwnFilesOf<ItemDropTable>(ItemDropTable.TryRead));

        Assert.Equal(records, table.ToRecords());

        var xml = ItemDropTableXml.Write(table, wrapping);
        Assert.Null(ItemDropTableXml.TryRead(xml, out var fromXml, out var wrappingFromXml));
        Assert.Equal(records, fromXml.ToRecords());
        Assert.Equal(wrapping, wrappingFromXml);

        var rebuilt = OriginalFile.Write(fromXml.ToRecords(), wrappingFromXml);
        Assert.Null(OriginalFile.TryRead(rebuilt, out var rebuiltRecords, out var rebuiltWrapping));
        Assert.Equal(records, rebuiltRecords);
        Assert.Equal(wrapping, rebuiltWrapping);
    }

    [Fact]
    public void TheItemDropTableServesTheSameItemsInEveryFormat()
    {
        var (path, _, wrapping, table) = Assert.Single(OwnFilesOf<ItemDropTable>(ItemDropTable.TryRead));
        var xml = Path.Combine(_converted.FullName, "drops.xml");
        var json = Path.Combine(_converted.FullName, "drops.json");
        File.WriteAllBytes(xml, ItemDropTableXml.Write(table, wrapping));
        File.WriteAllBytes(json, ItemDropTableJson.Write(table.Drops));

        var items = new[] { path, xml, json }
            .Select(file => ItemDrops.Load(file, _converted.FullName, out _, out var problem)?.Items ?? throw new InvalidOperationException(problem))
            .ToArray();

        Assert.Equal(table.Drops.Select(row => row.ItemId).Distinct(), items[0]);
        Assert.Equal(items[0], items[1]);
        Assert.Equal(items[0], items[2]);
    }

    [Fact]
    public void TheShopTableIsFoundByItsContentAndConvertsToXmlAndBackByteForByte()
    {
        var (_, records, wrapping, table) = Assert.Single(OwnFilesOf<ShopTable>(ShopTable.TryRead));

        Assert.Equal(records, table.ToRecords());

        var xml = ShopTableXml.Write(table, wrapping);
        Assert.Null(ShopTableXml.TryRead(xml, out var fromXml, out var wrappingFromXml));
        Assert.Equal(records, fromXml.ToRecords());
        Assert.Equal(wrapping, wrappingFromXml);

        var rebuilt = OriginalFile.Write(fromXml.ToRecords(), wrappingFromXml);
        Assert.Null(OriginalFile.TryRead(rebuilt, out var rebuiltRecords, out var rebuiltWrapping));
        Assert.Equal(records, rebuiltRecords);
        Assert.Equal(wrapping, rebuiltWrapping);
    }

    [Fact]
    public void TheShopTableSellsTheSameRowsInEveryFormat()
    {
        var (path, _, wrapping, table) = Assert.Single(OwnFilesOf<ShopTable>(ShopTable.TryRead));
        Assert.Null(table.TryGetListedRows(out var listed));
        Assert.NotEmpty(listed);
        byte[][] files = [File.ReadAllBytes(path), ShopTableXml.Write(table, wrapping), ShopTableJson.Write(listed)];

        foreach (var file in files)
        {
            Assert.Null(ShopTable.TryReadRows(file, out var rows));
            Assert.Equal(ShopTableJson.Write(listed), ShopTableJson.Write(rows));
        }
    }

    [Fact]
    public void TheItemTableIsFoundByItsContentAndConvertsToXmlAndBackByteForByte()
    {
        var (_, records, wrapping, table) = Assert.Single(OwnFilesOf<ItemDefTable>(ItemDefTable.TryRead));

        Assert.Equal(records, table.ToRecords());

        var xml = ItemDefTableXml.Write(table, wrapping);
        Assert.Null(ItemDefTableXml.TryRead(xml, out var fromXml, out var wrappingFromXml));
        Assert.Equal(records, fromXml.ToRecords());
        Assert.Equal(wrapping, wrappingFromXml);

        var rebuilt = OriginalFile.Write(fromXml.ToRecords(), wrappingFromXml);
        Assert.Null(OriginalFile.TryRead(rebuilt, out var rebuiltRecords, out var rebuiltWrapping));
        Assert.Equal(records, rebuiltRecords);
        Assert.Equal(wrapping, rebuiltWrapping);
    }

    [Fact]
    public void TheItemTableGivesTheSameItemsInEveryFormat()
    {
        var (path, _, wrapping, table) = Assert.Single(OwnFilesOf<ItemDefTable>(ItemDefTable.TryRead));
        var items = table.ToDefinitions();
        Assert.NotEmpty(items);
        byte[][] files = [File.ReadAllBytes(path), ItemDefTableXml.Write(table, wrapping), ItemDefTableJson.Write(items)];

        foreach (var file in files)
        {
            Assert.Null(ItemDefTable.TryReadDefinitions(file, out var read));
            Assert.Equal(ItemDefTableJson.Write(items), ItemDefTableJson.Write(read));
        }
    }

    [Fact]
    public void EveryRingIsGivenAsManyAbilitiesAsItHasGroupsAndSomeRingImprovesAWeapon()
    {
        // The client improves the weapon numbered w by the ability 32 + w.
        var (_, _, _, table) = Assert.Single(OwnFilesOf<ItemDefTable>(ItemDefTable.TryRead));
        var rings = table.ToDefinitions().Where(item => item.Type == (ItemType)25).ToArray();
        var abilities = new ItemAbilities(new ItemTable(rings), new Random(1));
        Assert.NotEmpty(rings);

        Assert.All(rings, ring => Assert.Equal(ring.OptionGroups!.Count, abilities.Roll(ring.ItemId)!.Options.Count));
        Assert.Contains(rings, ring => abilities.Roll(ring.ItemId)!.Options.Any(option => option.Type is >= 32 and < 44));
    }

    [Fact]
    public void EveryItemWithAbilitiesIsARingOrHasOneFixedAbilityToAGroup()
    {
        var (_, _, _, table) = Assert.Single(OwnFilesOf<ItemDefTable>(ItemDefTable.TryRead));
        var others = table.ToDefinitions().Where(item => item.OptionGroups is not null && item.Type != (ItemType)25).ToArray();

        Assert.Equal([(ItemType)23, (ItemType)24], others.Select(item => item.Type).Distinct().Order());
        Assert.All(others.SelectMany(item => item.OptionGroups!), group =>
        {
            var range = Assert.Single(group);
            Assert.Equal(range.From, range.To);
        });
        Assert.Contains(others, item => item.OptionGroups!.Any(group => group[0].Type == AbilityTypes.Necklace));
    }

    [Fact]
    public void TheBingoCardTableIsFoundByItsContentAndConvertsToXmlAndBackByteForByte()
    {
        var (_, records, wrapping, table) = Assert.Single(OwnFilesOf<BingoCardTable>(BingoCardTable.TryRead));

        Assert.Equal(records, table.ToRecords());

        var xml = BingoCardTableXml.Write(table, wrapping);
        Assert.DoesNotContain("objectKey=", System.Text.Encoding.UTF8.GetString(xml), StringComparison.Ordinal);
        Assert.Null(BingoCardTableXml.TryRead(xml, out var fromXml, out var wrappingFromXml));
        Assert.Equal(records, fromXml.ToRecords());
        Assert.Equal(wrapping, wrappingFromXml);
    }

    [Fact]
    public void TheBingoCardTableGivesTheSameCardsInEveryFormatAndEveryOneCanBePlayed()
    {
        var (path, _, wrapping, table) = Assert.Single(OwnFilesOf<BingoCardTable>(BingoCardTable.TryRead));
        var (_, _, _, items) = Assert.Single(OwnFilesOf<ItemDefTable>(ItemDefTable.TryRead));
        Assert.Null(table.TryGetDefinitions(out var cards));
        Assert.NotEmpty(cards);
        byte[][] files = [File.ReadAllBytes(path), BingoCardTableXml.Write(table, wrapping), BingoCardTableJson.Write(cards)];

        foreach (var file in files)
        {
            Assert.Null(BingoCardTable.TryReadDefinitions(file, out var read));
            Assert.Equal(BingoCardTableJson.Write(cards), BingoCardTableJson.Write(read));
        }

        Assert.Equal(cards.Count, new BingoCatalog(cards, new ItemTable(items.ToDefinitions())).Count);
    }

    [Fact]
    public void TheItemOptionTableIsFoundByItsContentAndConvertsToXmlAndBackByteForByte()
    {
        var (_, records, wrapping, table) = Assert.Single(OwnFilesOf<OptionTable>(OptionTable.TryRead));

        Assert.Equal(records, table.ToRecords());

        var xml = OptionTableXml.Write(table, wrapping);
        Assert.DoesNotContain("objectKey=", System.Text.Encoding.UTF8.GetString(xml), StringComparison.Ordinal);
        Assert.Null(OptionTableXml.TryRead(xml, out var fromXml, out var wrappingFromXml));
        Assert.Equal(records, fromXml.ToRecords());
        Assert.Equal(wrapping, wrappingFromXml);
    }

    [Fact]
    public void TheItemOptionTableGivesASetForEachCategoryOfClothesThatMakesOneInEveryFormat()
    {
        var (path, _, wrapping, table) = Assert.Single(OwnFilesOf<OptionTable>(OptionTable.TryRead));
        var (_, _, _, items) = Assert.Single(OwnFilesOf<ItemDefTable>(ItemDefTable.TryRead));
        var sets = table.ToDefinitions();
        byte[][] files = [File.ReadAllBytes(path), OptionTableXml.Write(table, wrapping), OptionTableJson.Write(sets)];

        foreach (var file in files)
        {
            Assert.Null(OptionTable.TryReadDefinitions(file, out var read));
            Assert.Equal(OptionTableJson.Write(sets), OptionTableJson.Write(read));
        }

        // One item of each kind of a category gives all of its set, health and gauge among it.
        var definitions = items.ToDefinitions();
        var bonuses = new SetBonuses(sets, new ItemTable(definitions));
        Assert.All([ItemCategory.Normal, ItemCategory.Premium], category =>
        {
            var pieces = definitions.Where(item => item.Category == category).DistinctBy(item => item.Type);
            var given = bonuses.AbilitiesOf(new WornEquipment([.. pieces.Select(item => new WornItem(item.ItemId, Options: null, ExpiresAt: null))]));

            Assert.Equal(sets.Single(set => set.Category == category).Bonuses, given.Options.Select(option => new OptionSetBonus(option.Type, option.Value)));
            Assert.True(given.ValueOf(AbilityTypes.Health) > 0);
            Assert.True(given.ValueOf(AbilityTypes.SpecialGauge) > 0);
        });
    }

    [Fact]
    public void EveryItemOfTheItemTableThatIsWornIsWornAsAPartAndNoOtherIs()
    {
        var (_, _, _, table) = Assert.Single(OwnFilesOf<ItemDefTable>(ItemDefTable.TryRead));
        var definitions = table.ToDefinitions();
        var items = new ItemTable(definitions);

        Assert.All(definitions, item =>
            Assert.Equal(item.Category == 0 ? 0 : 1, Enumerable.Range(0, 16).Count(part => items.IsWornAs(item.ItemId, (byte)part))));
    }

    [Fact]
    public void EveryItemTheShopTableSellsIsWornOrFillsABingoCardOrCanBeUsed()
    {
        var (_, _, _, shop) = Assert.Single(OwnFilesOf<ShopTable>(ShopTable.TryRead));
        var (_, _, _, itemTable) = Assert.Single(OwnFilesOf<ItemDefTable>(ItemDefTable.TryRead));
        Assert.Null(shop.TryGetListedRows(out var rows));
        var items = new ItemTable(itemTable.ToDefinitions());

        Assert.True(items.KnowsSoulPoints);
        Assert.All(rows.SelectMany(row => row.Items).Select(item => items.Find(item.ItemId)).Distinct(), item =>
            Assert.True(item!.Part is not null || item.Type is ItemType.BingoMaterial or ItemType.Rename or ItemType.SoulPoints, $"Item {item.ItemId} is of the type {item.Type}"));
    }

    [Fact]
    public void EveryRowOfTheShopTableIsSoldAndSoIsEveryBingoCardItNames()
    {
        var (_, _, _, shop) = Assert.Single(OwnFilesOf<ShopTable>(ShopTable.TryRead));
        var (_, _, _, itemTable) = Assert.Single(OwnFilesOf<ItemDefTable>(ItemDefTable.TryRead));
        var (_, _, _, cardTable) = Assert.Single(OwnFilesOf<BingoCardTable>(BingoCardTable.TryRead));
        Assert.Null(shop.TryGetListedRows(out var rows));
        Assert.Null(cardTable.TryGetDefinitions(out var cards));
        var items = new ItemTable(itemTable.ToDefinitions());
        var cardRows = rows.Count(row => row.BingoCardId is not null);
        Assert.NotEqual(0, cardRows);
        Assert.Equal([ShopCurrency.Cash], rows.Where(row => row.GivenGold is not null).Select(row => row.Currency).Distinct());

        var withCards = new ShopCatalog(rows, items, new BingoCatalog(cards, items));
        var without = new ShopCatalog(rows, items, BingoCatalog.None);

        Assert.Equal((rows.Count, 0), (withCards.Count, withCards.BingoRowsLeftOut));
        Assert.Equal((rows.Count - cardRows, cardRows), (without.Count, without.BingoRowsLeftOut));
    }

    [Fact]
    public void TheIdentifyCommandNamesEachTableTheServerReadsInExactlyOneOfTheClientsFiles()
    {
        var folder = Environment.GetEnvironmentVariable(FolderVariable);
        Assert.SkipWhen(string.IsNullOrEmpty(folder), $"No copy of the client's data files: {FolderVariable} names no folder");
        using var output = new StringWriter();

        var code = ClientDataCommand.Run([ClientDataCommand.IdentifyName, folder], output, TextWriter.Null, path => Directory.Exists(path) ? path : null);

        Assert.Equal(ClientDataCommand.Done, code);
        var lines = output.ToString().Split(Environment.NewLine);
        foreach (var table in new[] { "the client's item drop table", "the client's shop table", "the client's item table", "the client's bingo card table", "the client's item option table" })
        {
            Assert.Single(lines, line => line.EndsWith($": the client's own file of {table}", StringComparison.Ordinal));
        }
    }

    public void Dispose() => _converted.Delete(recursive: true);

    // Every file of the folder that is the client's own and holds the table `tryRead` reads.
    private static IEnumerable<(string Path, byte[] Records, EnvelopeWrapping Wrapping, T Table)> OwnFilesOf<T>(TableReader<T> tryRead)
    {
        var folder = Environment.GetEnvironmentVariable(FolderVariable);
        Assert.SkipWhen(string.IsNullOrEmpty(folder), $"No copy of the client's data files: {FolderVariable} names no folder");
        Assert.True(Directory.Exists(folder), $"{FolderVariable} names {folder}, which is no folder");

        foreach (var path in Directory.EnumerateFiles(folder).Order(StringComparer.Ordinal))
        {
            if (ClientDataFile.TryRead(path, out var file) is null
                && ClientDataFile.FormatOf(file) == ClientDataFormat.Original
                && OriginalFile.TryRead(file, out var records, out var wrapping) is null
                && tryRead(records, out var table) is null)
            {
                yield return (path, records, wrapping, table);
            }
        }
    }

    private delegate string? TableReader<T>(ReadOnlySpan<byte> records, out T table);
}
