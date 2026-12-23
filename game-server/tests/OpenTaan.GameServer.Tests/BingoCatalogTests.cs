using System.Text;
using Microsoft.Extensions.Configuration;
using OpenTaan.GameServer.Bingo;
using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Inventories;
using OpenTaan.Protocol.Bingo;
using OpenTaan.Protocol.Data;

namespace OpenTaan.Tests.GameServer;

/// <summary>The bingo cards the server knows, and reading them from the file a setting names. Every card and file is invented.</summary>
public sealed class BingoCatalogTests : IDisposable
{
    private const uint Gem = 530_001;
    private const uint Ring = 540_001;

    private static readonly ItemTable Items = new([new ItemDefinition(Gem, ItemType.BingoMaterial), new ItemDefinition(Ring, (ItemType)25)]);

    private static readonly BingoRewardDefinition RingReward = new(BingoRewardKind.Item, Ring, Weight: 1, Quantity: 1, 0, 0, 0);

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("bingo-");

    [Fact]
    public void ACardIsFoundByItsIdWithItsCellsInTheOrderOfTheirPositions()
    {
        var card = Card();
        var catalog = new BingoCatalog([card with { Cells = [.. card.Cells.Reverse()] }], Items);

        Assert.Equal(1, catalog.Count);
        Assert.Equal(Enumerable.Range(0, 9), catalog.Find(7)!.Cells.Select(cell => (int)cell.Position));
        Assert.Null(catalog.Find(8));
    }

    [Fact]
    public void ACardMayHaveEveryKindOfCellAndReward()
    {
        var card = WithCell(WithCell(Card(), 4, Free(4)), 8, new BingoCellDefinition(8, BingoCellKind.Ring, 9, Ring, 1)) with
        {
            GridSize = 3,
            RequiredLines = 8,
            Rewards =
            [
                RingReward with { Weight = 0, Variant1 = uint.MaxValue, Days = 30 },
                RingReward with { Expires = new DateTime(2009, 1, 31) },
                new BingoRewardDefinition(BingoRewardKind.Gold, 5000, 3, 0, 0, 0, 0),
                new BingoRewardDefinition(BingoRewardKind.Experience, 100, uint.MaxValue, 0, 0, 0, 0),
                new BingoRewardDefinition(BingoRewardKind.Item, Gem, 1, 4, 0, 0, 0),
            ],
        };

        Assert.NotNull(new BingoCatalog([card], Items).Find(7));
    }

    public static TheoryData<string, BingoCardDefinition> Refused()
    {
        var card = Card();
        return new TheoryData<string, BingoCardDefinition>
        {
            { "the client names no card 0", card with { CardId = 0 } },
            { "3 to 5 cells wide", card with { GridSize = 2, Cells = [.. card.Cells.Take(4)] } },
            { "3 to 5 cells wide", card with { GridSize = 6 } },
            { "from 1 to 8 lines", card with { RequiredLines = 0 } },
            { "from 1 to 8 lines", card with { RequiredLines = 9 } },
            { "each position from 0 to 8 once", card with { Cells = [.. card.Cells.Take(8)] } },
            { "each position from 0 to 8 once", WithCell(card, 8, card.Cells[0]) },
            { "each position from 0 to 8 once", WithCell(card, 8, card.Cells[8] with { Position = 9 }) },
            { "cell 2 is of no kind", WithCell(card, 2, card.Cells[2] with { Kind = (BingoCellKind)3 }) },
            { "cell 2 is free, yet takes a material", WithCell(card, 2, Free(2) with { MaterialItemId = Gem }) },
            { "cell 2 is free, yet takes a material", WithCell(card, 2, Free(2) with { Required = 1 }) },
            { "cell 2 is not free, yet takes no material", WithCell(card, 2, card.Cells[2] with { MaterialItemId = 0 }) },
            { "cell 2 is not free, yet takes no material", WithCell(card, 2, card.Cells[2] with { Required = 0 }) },
            { "no reward can be drawn", card with { Rewards = [] } },
            { "no reward can be drawn", card with { Rewards = [RingReward with { Weight = 0 }] } },
            { "a reward is of no kind", card with { Rewards = [RingReward with { Kind = 0 }] } },
            { "a reward gives nothing", card with { Rewards = [RingReward with { ItemIdOrAmount = 0 }] } },
            { "a reward gives nothing", card with { Rewards = [RingReward with { Quantity = 0 }] } },
            { "a reward gives more of an item than a stack holds", card with { Rewards = [RingReward with { Quantity = 65_536 }] } },
            { "a reward that expires lasts at least a day", card with { Rewards = [RingReward with { Days = 0 }] } },
            { "a bingo material that expires", card with { Rewards = [RingReward with { ItemIdOrAmount = Gem, Days = 7 }] } },
            { "a bingo material that expires", card with { Rewards = [RingReward with { ItemIdOrAmount = Gem, Expires = new DateTime(2009, 1, 31) }] } },
        };
    }

    [Theory]
    [MemberData(nameof(Refused), DisableDiscoveryEnumeration = true)]
    public void ACardThatCouldNotBePlayedIsRefusedSayingWhy(string expected, BingoCardDefinition card)
    {
        ArgumentNullException.ThrowIfNull(card);

        var refusal = Assert.Throws<ArgumentException>(() => new BingoCatalog([card], Items));

        Assert.Contains($"Card {card.CardId} cannot be played: ", refusal.Message, StringComparison.Ordinal);
        Assert.Contains(expected, refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void NoCardsAndTwoWithOneIdAreRefused()
    {
        Assert.Throws<ArgumentException>(() => new BingoCatalog([], Items));
        Assert.Contains("Two cards have the id 7", Assert.Throws<ArgumentException>(() => new BingoCatalog([Card(), Card()], Items)).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void NoFileNamedKnowsNoCard(string? file)
    {
        var catalog = BingoCatalog.LoadConfigured(BingoWith(file), _root.FullName, ItemTable.None, out var found, out var problem);

        Assert.Same(BingoCatalog.None, catalog);
        Assert.Equal((0, null, null), (catalog!.Count, found, problem));
        Assert.Null(catalog.Find(7));
    }

    [Fact]
    public void ANamedFileGivesItsCardsAndCanBeInAFolderAboveTheContentRoot()
    {
        var contentRoot = _root.CreateSubdirectory(Path.Combine("src", "bin", "Debug"));
        var path = Path.Combine(_root.CreateSubdirectory("client-data").FullName, "cards.json");
        File.WriteAllBytes(path, BingoCardTableJson.Write([Card()]));

        var catalog = BingoCatalog.LoadConfigured(BingoWith("client-data/cards.json"), contentRoot.FullName, Items, out var found, out var problem);

        Assert.Equal((path, null), (found, problem));
        Assert.Equal(3, catalog!.Find(7)!.GridSize);
    }

    [Fact]
    public void AFileNeedsTheClientsItemsToo()
    {
        File.WriteAllBytes(Path.Combine(_root.FullName, "cards.json"), BingoCardTableJson.Write([Card()]));

        Assert.Null(BingoCatalog.LoadConfigured(BingoWith("cards.json"), _root.FullName, ItemTable.None, out _, out var problem));
        Assert.StartsWith("Bingo:CardsFile needs Items:DefinitionsFile too", problem, StringComparison.Ordinal);
    }

    [Fact]
    public void AFileThatIsMissingOfAnotherTableOrOfCardsThatCannotBePlayedIsRefusedNamingIt()
    {
        Assert.Null(BingoCatalog.LoadConfigured(BingoWith("missing"), _root.FullName, Items, out _, out var missing));
        Assert.StartsWith("Bingo:CardsFile names missing, which is not in", missing, StringComparison.Ordinal);

        var path = Path.Combine(_root.FullName, "cards");
        var drops = new ItemDropTable([new GameItemDef(1, 0, 1, 0, 0, 0, string.Empty, 0, 0)], []);
        File.WriteAllBytes(path, OriginalFile.Write(drops.ToRecords(), default));
        Assert.Null(BingoCatalog.LoadConfigured(BingoWith("cards"), _root.FullName, Items, out _, out var other));
        Assert.Equal($"The bingo cards in {path} cannot be used: it holds the client's item drop table, not the client's bingo card table", other);

        File.WriteAllBytes(path, BingoCardTableJson.Write([Card() with { RequiredLines = 0 }]));
        Assert.Null(BingoCatalog.LoadConfigured(BingoWith("cards"), _root.FullName, Items, out _, out var unplayable));
        Assert.StartsWith($"The bingo cards in {path} cannot be used: Card 7 cannot be played: ", unplayable, StringComparison.Ordinal);
    }

    public void Dispose() => _root.Delete(recursive: true);

    // A card of nine gems, one line of which completes it.
    private static BingoCardDefinition Card() => new(
        CardId: 7,
        GridSize: 3,
        RequiredLines: 1,
        Cells: [.. Enumerable.Range(0, 9).Select(position => new BingoCellDefinition((byte)position, BingoCellKind.Material, (uint)position + 1, Gem, 1))],
        Rewards: [RingReward]);

    private static BingoCellDefinition Free(byte position) => new(position, BingoCellKind.Free, 0, 0, 0);

    private static BingoCardDefinition WithCell(BingoCardDefinition card, int index, BingoCellDefinition cell) =>
        card with { Cells = [.. card.Cells.Select((own, at) => at == index ? cell : own)] };

    private static IConfigurationSection BingoWith(string? file)
    {
        var json = file is null ? """{ "Bingo": { } }""" : $$"""{ "Bingo": { "CardsFile": "{{file}}" } }""";
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return new ConfigurationBuilder().AddJsonStream(stream).Build().GetSection(BingoOptions.Section);
    }
}
