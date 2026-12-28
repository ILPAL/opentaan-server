using OpenTaan.GameServer.Bingo;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Inventories;
using OpenTaan.GameServer.Rooms;
using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol;
using OpenTaan.Protocol.Accounts;
using OpenTaan.Protocol.Bingo;
using OpenTaan.Protocol.Characters;
using OpenTaan.Protocol.Items;
using OpenTaan.Protocol.Shop;

namespace OpenTaan.GameServer.Shop;

/// <summary>Buying from the shop.</summary>
/// <remarks>
/// <para>
/// The client sends a request for each row in the player's cart and counts the answers,
/// redrawing its balances once every row is answered. It never takes a price off a balance
/// itself, so the server charges, and sends each balance it changes as it is now, then each
/// inventory it changes, then the answer. A request is answered however it goes.
/// </para>
/// <para>
/// A request names the row and the price the client shows for it; what the row sells and
/// what it costs come from <see cref="ShopCatalog"/>. A price that is not the row's is
/// refused rather than charged, so no player pays a price it was not shown.
/// </para>
/// <para>
/// The player can ask to wear what it buys, and the client then names the part of the
/// appearance each item is worn as: one of the 16, or one past them for an item that is not
/// worn, which goes to the items page. A request to wear one as a part it is not made for is
/// refused: see <see cref="ItemTable.IsWornAs"/>.
/// </para>
/// <para>
/// A bingo material, such as the gems most rows paid in cash give with their item, goes in
/// the bingo inventory, as the client's bingo cards look for it there, whatever inventory
/// the client names for it. Which items are bingo materials comes from <see cref="ItemTable"/>.
/// </para>
/// <para>
/// A row paid in cash may also give gold, which the client lists with the row, before any
/// necklace adds to it.
/// </para>
/// <para>
/// A row may sell a bingo card. The client shows a card's reward before the player asks for
/// it, so the reward is drawn here, as the card is bought, and the card is sent with it.
/// </para>
/// <para>
/// The client refuses a row to a character below its lowest level before it asks, and has no
/// message for a server that does, so the answer is the error it does not explain.
/// </para>
/// </remarks>
public sealed partial class ShopHandlers(
    ShopCatalog catalog,
    ItemTable itemTable,
    ItemAbilities abilities,
    BingoCatalog cards,
    IShopStore store,
    ICharacterStore characters,
    RoomDirectory rooms,
    ClientClock clock,
    TimeProvider time,
    Random random,
    ILogger<ShopHandlers> logger)
{
    // The per cent a necklace adds to the gold a row paid in cash gives, as the client's text for it says.
    private const uint NecklaceGoldPercent = 10;

    /// <summary>Sells the character in the request's slot the row it names, if it can be sold.</summary>
    public async ValueTask BuyAsync(ClientSession session, PqShopBuyItem request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);

        var status = await SellAsync(session, request, cancellationToken).ConfigureAwait(false);
        session.Send(new PrShopBuyItem(status, request.WearsAfterBuying, request.ShopItemId));
    }

    private async ValueTask<BuyStatus> SellAsync(ClientSession session, PqShopBuyItem request, CancellationToken cancellationToken)
    {
        var slot = request.CharacterSlot;
        if (slot >= session.SelectedCharacterIds.Count || session.SelectedCharacterIds[slot] != request.CharacterId)
        {
            LogNotHeld(logger, session.Id, request.CharacterId, slot);
            return BuyStatus.Failed;
        }

        if (catalog.Find(request.ShopItemId) is not { } row)
        {
            LogNoSuchRow(logger, session.Id, request.ShopItemId);
            return BuyStatus.Failed;
        }

        if (request.Price != row.Price)
        {
            LogOtherPrice(logger, session.Id, request.ShopItemId, request.Price, row.Price);
            return BuyStatus.Failed;
        }

        var now = time.GetUtcNow();
        if (row.Items.Any(item => item.Days is { } days && now.AddDays(days) >= InventoryRules.LastExpiry))
        {
            LogTooLong(logger, session.Id, request.ShopItemId);
            return BuyStatus.Failed;
        }

        if (GrantsOf(slot, request, row) is not { } grants)
        {
            LogNotItsInventory(logger, session.Id, request.ShopItemId, slot);
            return BuyStatus.Failed;
        }

        if (grants.FirstOrDefault(grant => grant.WornAs is { } part && !itemTable.IsWornAs(grant.ItemId, part)) is { WornAs: { } wrong } misworn)
        {
            LogWrongPart(logger, session.Id, request.ShopItemId, misworn.ItemId, wrong);
            return BuyStatus.Failed;
        }

        row = row with { GivenGold = await GoldGivenAsync(request.CharacterId, row, now, cancellationToken).ConfigureAwait(false) };

        // The shop sells only cards that are in the catalog.
        var card = row.BingoCardId is { } cardId ? cards.Find(cardId) : null;
        var cardReward = card is null ? null : BingoRules.Draw(card.Rewards, random);
        var purchase = await store.BuyAsync(request.CharacterId, row, grants, cardReward, now, cancellationToken).ConfigureAwait(false);
        switch (purchase.Outcome)
        {
            case PurchaseOutcome.Bought:
                break;
            case PurchaseOutcome.NotEnoughMoney:
                // The client's message for gold names league money when the row is paid in it.
                return row.Currency == ShopCurrency.Cash ? BuyStatus.NotEnoughCash : BuyStatus.NotEnoughGold;
            case PurchaseOutcome.InventoryFull:
                return BuyStatus.InventoryFull;
            case PurchaseOutcome.BingoCardsFull:
                return BuyStatus.BingoLimit;
            case PurchaseOutcome.LevelTooLow:
                LogLevelTooLow(logger, session.Id, request.CharacterId, row.ShopItemId, row.MinimumLevel);
                return BuyStatus.Failed;
            default:
                return BuyStatus.Failed;
        }

        LogBought(logger, session.Id, request.CharacterId, row.ShopItemId, row.Price, row.Currency);
        IPacket balance = row.Currency switch
        {
            ShopCurrency.Gold => PcUpdateMoney.GoldOf(slot, purchase.Balance),
            ShopCurrency.LeagueMoney => new PcUpdateMoney(slot, MoneyKind.LeagueMoney, purchase.Balance, LimitShown: 0, ShowsLimit: false),
            _ => KeptCash(session, slot, purchase.Balance),
        };
        session.Send(balance);
        if (purchase.GoldAfterGift is { } gold)
        {
            session.Send(PcUpdateMoney.GoldOf(slot, gold));
        }

        foreach (var update in ClientInventory.UpdatesOf(slot, purchase.Items, purchase.Changed, clock))
        {
            session.Send(update);
        }

        if (purchase.Card is { } bought && card is not null)
        {
            session.Send(new PcAddBingoCard(slot, ClientBingo.CardOf(bought), ClientBingo.DetailOf(bought, card)));
        }

        if (purchase.Changed.Contains(InventoryKind.Equipment)
            && await characters.FindByIdAsync(request.CharacterId, cancellationToken).ConfigureAwait(false) is { } character)
        {
            rooms.Refresh(session, character);
        }

        return BuyStatus.Bought;
    }

    // The gold the row gives this buyer: more to one who wears a necklace, for a row paid in
    // cash, unless the necklace has expired.
    private async ValueTask<uint?> GoldGivenAsync(uint characterId, ShopRow row, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (row is not { GivenGold: { } gold, Currency: ShopCurrency.Cash }
            || await characters.FindByIdAsync(characterId, cancellationToken).ConfigureAwait(false) is not { } buyer
            || buyer.Worn.OptionsAt(now).Options.All(option => option.Type != AbilityTypes.Necklace))
        {
            return row.GivenGold;
        }

        return (uint)Math.Min(uint.MaxValue, gold + ((ulong)gold * NecklaceGoldPercent / 100));
    }

    // Where each of the row's items goes, or null when the request names an inventory that
    // is not this character's. An item is worn only when the player asked to wear what it
    // buys and the client names a part of the appearance for it in the equipment. A bingo
    // material goes in the bingo inventory, with no variants, which the client never draws.
    private ItemGrant[]? GrantsOf(byte slot, PqShopBuyItem request, ShopRow row)
    {
        var equipment = InventoryTypeIds.Of(slot, InventoryKind.Equipment);
        var items = InventoryTypeIds.Of(slot, InventoryKind.Items);
        var grants = new ItemGrant[row.Items.Count];
        for (var line = 0; line < row.Items.Count; line++)
        {
            var target = line == 0 ? request.FirstItem : request.SecondItem;
            if (target.ItemInventoryTypeId != items || (target.InventoryTypeId != equipment && target.InventoryTypeId != items))
            {
                return null;
            }

            var item = row.Items[line];
            if (itemTable.Find(item.ItemId)?.Type == ItemType.BingoMaterial)
            {
                grants[line] = new ItemGrant(item.ItemId, item.Quantity, item.Days, WornAs: null, 0, 0, 0, InventoryKind.Bingo);
                continue;
            }

            var worn = request.WearsAfterBuying && target.InventoryTypeId == equipment && target.PartPosition < AppearanceSlot.Count;
            grants[line] = new ItemGrant(item.ItemId, item.Quantity, item.Days, worn ? target.PartPosition : null,
                target.Variant1, target.Variant2, target.Variant3, Options: abilities.Roll(item.ItemId));
        }

        return grants;
    }

    private static PcUpdateCash KeptCash(ClientSession session, byte slot, uint cash)
    {
        session.KeepCash(slot, cash);
        return new PcUpdateCash(cash, slot);
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Connection {ConnectionId} asked to buy for character {CharacterId} in slot {Slot}, which it does not play there; refused")]
    private static partial void LogNotHeld(ILogger logger, long connectionId, uint characterId, byte slot);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Connection {ConnectionId} asked to buy shop row {ShopItemId}, which the shop does not sell; refused")]
    private static partial void LogNoSuchRow(ILogger logger, long connectionId, uint shopItemId);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Connection {ConnectionId} was shown {Shown} for shop row {ShopItemId}, which costs {Price}; refused")]
    private static partial void LogOtherPrice(ILogger logger, long connectionId, uint shopItemId, uint shown, uint price);

    [LoggerMessage(Level = LogLevel.Error,
        Message = "Connection {ConnectionId} asked to buy shop row {ShopItemId}, whose items last past any day the client can show; refused")]
    private static partial void LogTooLong(ILogger logger, long connectionId, uint shopItemId);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Connection {ConnectionId} asked for shop row {ShopItemId} to go to an inventory not of the character in slot {Slot}; refused")]
    private static partial void LogNotItsInventory(ILogger logger, long connectionId, uint shopItemId, byte slot);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Connection {ConnectionId} asked to wear item {ItemId} of shop row {ShopItemId} as part {Part}, which the item table does not make it for; refused")]
    private static partial void LogWrongPart(ILogger logger, long connectionId, uint shopItemId, uint itemId, byte part);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Connection {ConnectionId} asked to buy shop row {ShopItemId} for character {CharacterId}, which is below its lowest level, {MinimumLevel}; refused")]
    private static partial void LogLevelTooLow(ILogger logger, long connectionId, uint characterId, uint shopItemId, ushort? minimumLevel);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Connection {ConnectionId}: character {CharacterId} bought shop row {ShopItemId} for {Price} {Currency}")]
    private static partial void LogBought(ILogger logger, long connectionId, uint characterId, uint shopItemId, uint price, ShopCurrency currency);
}
