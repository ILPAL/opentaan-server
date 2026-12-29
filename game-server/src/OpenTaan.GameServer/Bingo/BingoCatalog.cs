using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Inventories;
using OpenTaan.Protocol.Bingo;

namespace OpenTaan.GameServer.Bingo;

/// <summary>Where the server finds the bingo cards.</summary>
public sealed class BingoOptions
{
    public const string Section = "Bingo";

    /// <summary>
    /// The client's bingo card table, kept beside the server: its own file, its XML or the
    /// JSON of what the server uses, told apart by their content. A relative path is looked
    /// for from the server's folder up. Unset, there are no bingo cards; set, it needs
    /// <see cref="ItemOptions.DefinitionsFile"/> too, to tell the bingo materials a card
    /// gives. See <see cref="BingoCatalog"/>.
    /// </summary>
    public string? CardsFile { get; set; }
}

/// <summary>The bingo cards there are, as the client has them in its own game data.</summary>
/// <remarks>
/// A row of the shop names the card it sells and nothing of what is on it, and the client
/// draws a card from its own table, so the server must have the same cards. They come from
/// a file whoever runs the server keeps beside it, named by
/// <see cref="BingoOptions.CardsFile"/>; without one there are none. A card that could never
/// be completed, or whose reward could not be given, is refused.
/// </remarks>
public sealed class BingoCatalog
{
    private const int NarrowestGrid = 3;
    private const int WidestGrid = 5;

    private readonly Dictionary<uint, BingoCardDefinition> _cards;

    /// <summary>The cards <paramref name="cards"/>, the bingo materials among whose rewards <paramref name="items"/> say which are.</summary>
    /// <exception cref="ArgumentException">There are no cards, two share an id, or one cannot be played.</exception>
    public BingoCatalog(IReadOnlyList<BingoCardDefinition> cards, ItemTable items)
    {
        ArgumentNullException.ThrowIfNull(cards);
        ArgumentNullException.ThrowIfNull(items);
        if (cards.Count == 0)
        {
            throw new ArgumentException("A table of bingo cards must hold at least one.", nameof(cards));
        }

        _cards = [];
        foreach (var card in cards)
        {
            if ((Problem(card) ?? CellProblem(card) ?? RewardProblem(card, items)) is { } problem)
            {
                throw new ArgumentException($"Card {card.CardId} cannot be played: {problem}.", nameof(cards));
            }

            // The client draws a card's cells in the order it is sent them.
            if (!_cards.TryAdd(card.CardId, card with { Cells = [.. card.Cells.OrderBy(cell => cell.Position)] }))
            {
                throw new ArgumentException($"Two cards have the id {card.CardId}.", nameof(cards));
            }
        }
    }

    private BingoCatalog()
    {
        _cards = [];
    }

    /// <summary>The cards of a server with no file of them: there are none.</summary>
    public static BingoCatalog None { get; } = new();

    /// <summary>The cards there are.</summary>
    public int Count => _cards.Count;

    /// <summary>The card with <paramref name="cardId"/>, its cells in the order of their positions, or null when there is none.</summary>
    public BingoCardDefinition? Find(uint cardId) => _cards.GetValueOrDefault(cardId);

    /// <summary>
    /// The configured cards: those of the file <paramref name="bingo"/> names, found as
    /// <see cref="LocalFiles.Locate"/> finds a file from <paramref name="contentRoot"/>, in
    /// any <see cref="ClientDataFormat"/>, or <see cref="None"/> when it names none.
    /// </summary>
    /// <param name="bingo">The bingo settings.</param>
    /// <param name="contentRoot">Where a relative file is looked for first.</param>
    /// <param name="items">The client's items, which say which items are bingo materials.</param>
    /// <param name="found">Where the file was found, once it is.</param>
    /// <param name="problem">Why the named file cannot be used, for the message the server refuses to start with.</param>
    /// <returns>The cards, or null when the named file cannot be used.</returns>
    public static BingoCatalog? LoadConfigured(IConfigurationSection bingo, string contentRoot, ItemTable items, out string? found, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(bingo);
        ArgumentNullException.ThrowIfNull(items);
        const string Setting = $"{BingoOptions.Section}:{nameof(BingoOptions.CardsFile)}";

        found = null;
        problem = null;
        var file = bingo[nameof(BingoOptions.CardsFile)];
        if (string.IsNullOrEmpty(file))
        {
            return None;
        }

        if (items.Count == 0)
        {
            problem = $"{Setting} needs {ItemOptions.Section}:{nameof(ItemOptions.DefinitionsFile)} too: without the client's items "
                + "the server cannot tell which items the cards give are bingo materials, which go in the bingo inventory";
            return null;
        }

        found = LocalFiles.Locate(file, contentRoot);
        if (found is null)
        {
            problem = $"{Setting} names {file}, which is not in {contentRoot} or any folder above it";
            return null;
        }

        IReadOnlyList<BingoCardDefinition> cards = [];
        var refusal = ClientDataFile.TryRead(found, out var bytes) ?? BingoCardTable.TryReadDefinitions(bytes, out cards);
        BingoCatalog? catalog = null;
        if (refusal is null)
        {
            try
            {
                catalog = new BingoCatalog(cards, items);
            }
            catch (ArgumentException exception)
            {
                refusal = exception.Message;
            }
        }

        problem = refusal is null ? null : $"The bingo cards in {found} cannot be used: {refusal}";
        return catalog;
    }

    private static string? Problem(BingoCardDefinition card)
    {
        // Every row, every column and the two diagonals.
        var lines = (2 * card.GridSize) + 2;
        var cells = card.GridSize * card.GridSize;
        return card.CardId == 0 ? "the client names no card 0"
            : card.GridSize is < NarrowestGrid or > WidestGrid ? $"a card is {NarrowestGrid} to {WidestGrid} cells wide"
            : card.RequiredLines == 0 || card.RequiredLines > lines ? $"it takes from 1 to {lines} lines to complete"
            : !card.Cells.Select(cell => (int)cell.Position).Order().SequenceEqual(Enumerable.Range(0, cells)) ? $"its cells take each position from 0 to {cells - 1} once"
            : null;
    }

    private static string? CellProblem(BingoCardDefinition card) => card.Cells
        .Select(cell => cell switch
        {
            _ when !Enum.IsDefined(cell.Kind) => $"cell {cell.Position} is of no kind the client has",
            { Kind: BingoCellKind.Free } and not { MaterialItemId: 0, Required: 0 } => $"cell {cell.Position} is free, yet takes a material",
            { Kind: not BingoCellKind.Free } and ({ MaterialItemId: 0 } or { Required: 0 }) => $"cell {cell.Position} is not free, yet takes no material",
            _ => null,
        })
        .FirstOrDefault(problem => problem is not null);

    private static string? RewardProblem(BingoCardDefinition card, ItemTable items) =>
        card.Rewards.All(reward => reward.Weight == 0) ? "no reward can be drawn"
        : card.Rewards.Select(reward => RewardProblem(reward, items)).FirstOrDefault(problem => problem is not null);

    private static string? RewardProblem(BingoRewardDefinition reward, ItemTable items) => reward switch
    {
        _ when !Enum.IsDefined(reward.Kind) => "a reward is of no kind the client has",
        { ItemIdOrAmount: 0 } or { Kind: BingoRewardKind.Item, Quantity: 0 } => "a reward gives nothing",
        { Kind: BingoRewardKind.Item, Quantity: > ushort.MaxValue } => "a reward gives more of an item than a stack holds",
        { Days: 0 } => "a reward that expires lasts at least a day",
        { Kind: BingoRewardKind.Item } and ({ Days: not null } or { Expires: not null }) when items.Find(reward.ItemIdOrAmount)?.Type == ItemType.BingoMaterial =>
            "it gives a bingo material that expires, and the client never looks for expired items in the bingo inventory",
        _ => null,
    };
}
