using System.Text;
using Microsoft.Extensions.Configuration;
using OpenTaan.GameServer.Bingo;
using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Inventories;
using OpenTaan.GameServer.Shop;
using OpenTaan.Protocol.Data;

namespace OpenTaan.Tests.GameServer;

/// <summary>The shop's rows, and reading them from the file a setting names, in any form. Every row and file is invented.</summary>
public sealed class ShopCatalogTests : IDisposable
{
    private const string ValidFile = """
        {
          "rows": [
            { "shopItemId": 7001, "currency": "Gold", "price": 1500, "items": [ { "itemId": 520001, "quantity": 1, "days": 7 } ] },
            { "shopItemId": 7002, "currency": "Cash", "price": 900, "items": [ { "itemId": 520002, "quantity": 1 }, { "itemId": 530001, "quantity": 5 } ] },
            { "shopItemId": 7003, "currency": "LeagueMoney", "price": 0, "items": [ { "itemId": 520003, "quantity": 2 } ] }
          ]
        }
        """;

    // The client's items, which a configured shop needs to tell its bingo materials.
    private static readonly ItemTable Items = new([new ItemDefinition(590_001, ItemType.Rename)]);

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("shop-");

    [Fact]
    public void ANamedFileGivesItsRowsAndCanBeInAFolderAboveTheContentRoot()
    {
        // As when the server is started from its build output rather than its project.
        var contentRoot = _root.CreateSubdirectory(Path.Combine("src", "bin", "Debug"));
        var data = _root.CreateSubdirectory("client-data");
        File.WriteAllText(Path.Combine(data.FullName, "shop.json"), ValidFile);

        var shop = ShopCatalog.LoadConfigured(ShopWith("client-data/shop.json"), contentRoot.FullName, Items, BingoCatalog.None, out var found, out var problem);

        Assert.Null(problem);
        Assert.Equal(Path.Combine(data.FullName, "shop.json"), found);
        Assert.Equal(3, shop!.Count);
        var row = shop.Find(7002)!;
        Assert.Equal((ShopCurrency.Cash, 900u), (row.Currency, row.Price));
        Assert.Equal([new ShopRowItem(520_002, 1), new ShopRowItem(530_001, 5)], row.Items);
        Assert.Equal([new ShopRowItem(520_001, 1, Days: 7)], shop.Find(7001)!.Items);
        Assert.Equal(ShopCurrency.LeagueMoney, shop.Find(7003)!.Currency);
        Assert.Null(shop.Find(7004));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void NoFileNamedClosesTheShop(string? file)
    {
        var shop = ShopCatalog.LoadConfigured(ShopWith(file), _root.FullName, ItemTable.None, BingoCatalog.None, out var found, out var problem);

        Assert.Same(ShopCatalog.Closed, shop);
        Assert.Equal((0, null, null), (shop!.Count, found, problem));
        Assert.Null(shop.Find(7001));
    }

    [Fact]
    public void AFileNotThereIsRefusedNamingTheSettingAndWhereItWasLookedFor()
    {
        Assert.Null(ShopCatalog.LoadConfigured(ShopWith("missing.json"), _root.FullName, Items, BingoCatalog.None, out _, out var problem));
        Assert.Contains("Shop:CatalogFile", problem, StringComparison.Ordinal);
        Assert.Contains("missing.json", problem, StringComparison.Ordinal);
        Assert.Contains(_root.FullName, problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("""{ "rows": [] }""")]
    [InlineData("""{ "row": [ { "shopItemId": 1, "currency": "Gold", "price": 1, "items": [ { "itemId": 1, "quantity": 1 } ] } ] }""")]
    [InlineData("""{ "rows": [ { "shopItemId": 0, "currency": "Gold", "price": 1, "items": [ { "itemId": 1, "quantity": 1 } ] } ] }""")]
    [InlineData("""{ "rows": [ { "shopItemId": 1, "currency": "Gems", "price": 1, "items": [ { "itemId": 1, "quantity": 1 } ] } ] }""")]
    [InlineData("""{ "rows": [ { "shopItemId": 1, "currency": "Gold", "price": -1, "items": [ { "itemId": 1, "quantity": 1 } ] } ] }""")]
    [InlineData("""{ "rows": [ { "shopItemId": 1, "currency": "Gold", "items": [ { "itemId": 1, "quantity": 1 } ] } ] }""")]
    [InlineData("""{ "rows": [ { "shopItemId": 1, "currency": "Gold", "price": 1, "items": [] } ] }""")]
    [InlineData("""{ "rows": [ { "shopItemId": 1, "currency": "Gold", "price": 1, "items": [ { "itemId": 1, "quantity": 1 }, { "itemId": 2, "quantity": 1 }, { "itemId": 3, "quantity": 1 } ] } ] }""")]
    [InlineData("""{ "rows": [ { "shopItemId": 1, "currency": "Gold", "price": 1, "items": [ { "itemId": 0, "quantity": 1 } ] } ] }""")]
    [InlineData("""{ "rows": [ { "shopItemId": 1, "currency": "Gold", "price": 1, "items": [ { "itemId": 1, "quantity": 0 } ] } ] }""")]
    [InlineData("""{ "rows": [ { "shopItemId": 1, "currency": "Gold", "price": 1, "items": [ { "itemId": 1, "quantity": 65536 } ] } ] }""")]
    [InlineData("""{ "rows": [ { "shopItemId": 1, "currency": "Gold", "price": 1, "items": [ { "itemId": 1, "quantity": 1, "days": 0 } ] } ] }""")]
    [InlineData("""{ "rows": [ { "shopItemId": 1, "currency": "Gold", "price": 1, "items": [ { "itemId": 1, "quantity": 1, "dayz": 7 } ] } ] }""")]
    [InlineData("""{ "rows": [ { "shopItemId": 1, "currency": "Gold", "price": 1, "items": [ { "itemId": 1, "quantity": 1 } ] }, { "shopItemId": 1, "currency": "Cash", "price": 2, "items": [ { "itemId": 2, "quantity": 1 } ] } ] }""")]
    [InlineData("""{ "rows": [ null ] }""")]
    [InlineData("""{ "rows": [ { "shopItemId": 1, "currency": "Gold", "price": 1, "items": [ null ] } ] }""")]
    [InlineData("""<ShopTable compressed="true" scrambleKey="0"><Stocks /></ShopTable>""")]
    public void AFileThatIsNoShopIsRefusedNamingIt(string contents)
    {
        var path = Path.Combine(_root.FullName, "shop.json");
        File.WriteAllText(path, contents);

        Assert.Null(ShopCatalog.LoadConfigured(ShopWith("shop.json"), _root.FullName, Items, BingoCatalog.None, out _, out var problem));
        Assert.Contains(path, problem, StringComparison.Ordinal);
    }

    [Fact]
    public void TheClientsOwnFileOfTheTableAndItsXmlSellAsItsJsonDoes()
    {
        var table = new ShopTable(
            [
                new KeyedPlace<StockDef>(1, new ObjectPlace<StockDef>(0, new StockDef(1, 10, "Rose", string.Empty, string.Empty, 1, 0,
                [
                    new ObjectPlace<StockInst>(1, Row(7001, item: 520_001, days: 7, currency: 0, price: 1500)),
                    new ObjectPlace<StockInst>(2, Row(7002, item: 520_002, days: 0, currency: 1, price: 900)),
                ]))),
            ],
            [new KeyedPlace<StockInst>(7001, new ObjectPlace<StockInst>(1, null)), new KeyedPlace<StockInst>(7002, new ObjectPlace<StockInst>(2, null))]);
        Assert.Null(table.TryGetListedRows(out var rows));
        var wrapping = new EnvelopeWrapping(Compressed: true, ScrambleKey: 0x0BADF00D);
        File.WriteAllBytes(Path.Combine(_root.FullName, "own"), OriginalFile.Write(table.ToRecords(), wrapping));
        File.WriteAllBytes(Path.Combine(_root.FullName, "xml"), ShopTableXml.Write(table, wrapping));
        File.WriteAllBytes(Path.Combine(_root.FullName, "json"), ShopTableJson.Write(rows));

        foreach (var file in new[] { "own", "xml", "json" })
        {
            var shop = ShopCatalog.LoadConfigured(ShopWith(file), _root.FullName, Items, BingoCatalog.None, out _, out var problem);

            Assert.Null(problem);
            Assert.Equal(2, shop!.Count);
            Assert.Equal((ShopCurrency.Gold, 1500u), (shop.Find(7001)!.Currency, shop.Find(7001)!.Price));
            Assert.Equal([new ShopRowItem(520_001, 1, Days: 7)], shop.Find(7001)!.Items);
            Assert.Equal([new ShopRowItem(520_002, 1)], shop.Find(7002)!.Items);
        }
    }

    [Fact]
    public void ARowThatGivesABingoMaterialIsSold()
    {
        File.WriteAllText(Path.Combine(_root.FullName, "shop.json"), ValidFile);
        var items = new ItemTable([new ItemDefinition(530_001, ItemType.BingoMaterial), new ItemDefinition(520_001, ItemType.Rename)]);

        var shop = ShopCatalog.LoadConfigured(ShopWith("shop.json"), _root.FullName, items, BingoCatalog.None, out _, out var problem);

        Assert.Null(problem);
        Assert.Equal(3, shop!.Count);
        Assert.Equal([new ShopRowItem(520_002, 1), new ShopRowItem(530_001, 5)], shop.Find(7002)!.Items);
    }

    [Fact]
    public void AShopFileNeedsTheClientsItemsToTellItsBingoMaterials()
    {
        File.WriteAllText(Path.Combine(_root.FullName, "shop.json"), ValidFile);

        Assert.Null(ShopCatalog.LoadConfigured(ShopWith("shop.json"), _root.FullName, ItemTable.None, BingoCatalog.None, out _, out var problem));
        Assert.Equal(
            "Shop:CatalogFile needs Items:DefinitionsFile too: without the client's items the server cannot tell which items the shop's rows give are bingo materials, which go in the bingo inventory",
            problem);
    }

    [Fact]
    public void ARowThatGivesABingoMaterialThatExpiresIsRefused()
    {
        var items = new ItemTable([new ItemDefinition(530_001, ItemType.BingoMaterial)]);
        ShopRow[] rows = [new ShopRow(7, ShopCurrency.Gold, 1, [new ShopRowItem(520_001, 1), new ShopRowItem(530_001, 3, Days: 7)])];

        var problem = Assert.Throws<ArgumentException>(() => new ShopCatalog(rows, items, BingoCatalog.None));

        Assert.StartsWith(
            "Row 7 cannot be sold: it gives a bingo material that expires, and the client never looks for expired items in the bingo inventory.",
            problem.Message,
            StringComparison.Ordinal);
        Assert.NotNull(new ShopCatalog(rows));
    }

    [Fact]
    public void ARowThatSaysItGivesGoldAndGivesNoneIsRefused()
    {
        ShopRow[] rows = [new ShopRow(7, ShopCurrency.Cash, 1, [new ShopRowItem(520_001, 1)], GivenGold: 0)];

        Assert.Throws<ArgumentException>(() => new ShopCatalog(rows));
    }

    [Fact]
    public void ARowThatGivesABingoMaterialIsStillRefusedWhenItCouldNotBeSold()
    {
        var items = new ItemTable([new ItemDefinition(530_001, ItemType.BingoMaterial)]);
        ShopRow[] rows = [new ShopRow(7, ShopCurrency.Gold, 1, [new ShopRowItem(530_001, Quantity: 0)])];

        Assert.Throws<ArgumentException>(() => new ShopCatalog(rows, items, BingoCatalog.None));
    }

    [Fact]
    public void TheClientsOwnFileOfAnotherTableIsRefusedNamingTheTableItHolds()
    {
        byte[] drops = [.. Encoded.UInt32(1), .. Encoded.UInt16(2561), .. Encoded.UInt16(0x47AA), .. Encoded.UInt32(0x18340418), .. Encoded.UInt16(0), .. new byte[22], .. Encoded.UInt32(0)];
        var path = Path.Combine(_root.FullName, "shop");
        File.WriteAllBytes(path, OriginalFile.Write(drops, default));

        Assert.Null(ShopCatalog.LoadConfigured(ShopWith("shop"), _root.FullName, Items, BingoCatalog.None, out _, out var problem));
        Assert.Equal($"The shop's rows in {path} cannot be used: it holds the client's item drop table, not the client's shop table", problem);
    }

    [Fact]
    public void ARowThatSellsABingoCardIsSoldWhenThereAreCardsAndLeftOutAndCountedWhenThereAreNone()
    {
        ShopRow[] rows =
        [
            new ShopRow(7, ShopCurrency.Gold, 1, [], SessionHarness.BingoCardId),
            new ShopRow(8, ShopCurrency.Gold, 1, [new ShopRowItem(520_001, 1)], SessionHarness.BingoCardId, MinimumLevel: 51),
            new ShopRow(9, ShopCurrency.Gold, 1, [new ShopRowItem(520_001, 1)]),
        ];

        var withCards = new ShopCatalog(rows, Items, SessionHarness.TestBingo);
        var without = new ShopCatalog(rows, Items, BingoCatalog.None);

        Assert.Equal((3, 0), (withCards.Count, withCards.BingoRowsLeftOut));
        Assert.Equal(rows[1], withCards.Find(8));
        Assert.Equal((1, 2), (without.Count, without.BingoRowsLeftOut));
        Assert.Null(without.Find(7));
        Assert.NotNull(without.Find(9));
    }

    [Theory]
    [InlineData(82u, "Row 7 cannot be sold: it sells bingo card 82, which is not among the bingo cards.")]
    [InlineData(0u, "Row 7 cannot be sold: the client names no bingo card 0.")]
    public void ARowThatSellsABingoCardThereIsNotIsRefused(uint cardId, string expected)
    {
        var refusal = Assert.Throws<ArgumentException>(
            () => new ShopCatalog([new ShopRow(7, ShopCurrency.Gold, 1, [], cardId)], Items, SessionHarness.TestBingo));

        Assert.StartsWith(expected, refusal.Message, StringComparison.Ordinal);
    }

    public void Dispose() => _root.Delete(recursive: true);

    private static StockInst Row(uint id, uint item, ushort days, byte currency, uint price) =>
        new(id, new ObjectPlace<StockDef>(0, null), item, 1, days, 0, 0, 0, BingoCardId: 0, GivenGold: 0, currency, price, Field30: 0, Field34: string.Empty, Field38: 1);

    private static IConfigurationSection ShopWith(string? file)
    {
        var json = file is null ? """{ "Shop": { } }""" : $$"""{ "Shop": { "CatalogFile": "{{file}}" } }""";
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return new ConfigurationBuilder().AddJsonStream(stream).Build().GetSection(ShopOptions.Section);
    }
}
