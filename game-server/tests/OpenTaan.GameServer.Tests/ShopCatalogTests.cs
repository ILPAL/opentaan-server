using System.Text;
using Microsoft.Extensions.Configuration;
using OpenTaan.GameServer.Shop;

namespace OpenTaan.Tests.GameServer;

/// <summary>The shop's rows, and reading them from the file a setting names. Every row and file is invented.</summary>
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

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("shop-");

    [Fact]
    public void ANamedFileGivesItsRowsAndCanBeInAFolderAboveTheContentRoot()
    {
        // As when the server is started from its build output rather than its project.
        var contentRoot = _root.CreateSubdirectory(Path.Combine("src", "bin", "Debug"));
        var data = _root.CreateSubdirectory("client-data");
        File.WriteAllText(Path.Combine(data.FullName, "shop.json"), ValidFile);

        var shop = ShopCatalog.LoadConfigured(ShopWith("client-data/shop.json"), contentRoot.FullName, out var found, out var problem);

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
        var shop = ShopCatalog.LoadConfigured(ShopWith(file), _root.FullName, out var found, out var problem);

        Assert.Same(ShopCatalog.Closed, shop);
        Assert.Equal((0, null, null), (shop!.Count, found, problem));
        Assert.Null(shop.Find(7001));
    }

    [Fact]
    public void AFileNotThereIsRefusedNamingTheSettingAndWhereItWasLookedFor()
    {
        Assert.Null(ShopCatalog.LoadConfigured(ShopWith("missing.json"), _root.FullName, out _, out var problem));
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
    public void AFileThatIsNoShopIsRefusedNamingIt(string contents)
    {
        var path = Path.Combine(_root.FullName, "shop.json");
        File.WriteAllText(path, contents);

        Assert.Null(ShopCatalog.LoadConfigured(ShopWith("shop.json"), _root.FullName, out _, out var problem));
        Assert.Contains(path, problem, StringComparison.Ordinal);
    }

    public void Dispose() => _root.Delete(recursive: true);

    private static IConfigurationSection ShopWith(string? file)
    {
        var json = file is null ? """{ "Shop": { } }""" : $$"""{ "Shop": { "CatalogFile": "{{file}}" } }""";
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return new ConfigurationBuilder().AddJsonStream(stream).Build().GetSection(ShopOptions.Section);
    }
}
