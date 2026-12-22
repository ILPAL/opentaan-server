using OpenTaan.GameServer.Inventories;

namespace OpenTaan.Tests.Storage;

public abstract partial class CharacterStoreContract
{
    // An invented item that renames its owner's character.
    private const uint RenameCard = 590_001;

    private static readonly DateTimeOffset UsedAt = GrantedAt.AddHours(1);

    [Fact]
    public async Task ARenameGivesTheCharacterItsNewNameWhereverItIsFoundAndTakesOneOfTheItemOnceReopened()
    {
        var store = await NewStoreAsync();
        var (kimi, rong) = await TwoCharactersAsync(store);
        var items = (IInventoryStore)store;
        var owned = (await items.GrantAsync(kimi, [Grant(500_001), Grant(RenameCard, quantity: 3)], GrantedAt, Cancel)).Items;
        var before = (await store.FindByIdAsync(kimi, Cancel))!;

        var renamed = await items.RenameAsync(kimi, Used(owned[1]), "Phương", UsedAt, Cancel);

        StoredItem[] left = [owned[0], owned[1] with { Details = owned[1].Details with { Quantity = 2 } }];
        Assert.Equal(RenameOutcome.Renamed, renamed.Outcome);
        Assert.Equal(left, renamed.Items);
        Assert.Equal([InventoryKind.Items], renamed.Changed);
        var reopened = await ReopenAsync(store);
        var after = before with { Info = before.Info with { Name = "Phương" } };
        Assert.Equal(after, await reopened.FindByIdAsync(kimi, Cancel));
        Assert.Equal([after], await reopened.FindByAccountAsync(1001, Cancel));
        Assert.Equal(left, await ((IInventoryStore)reopened).ReadItemsAsync(kimi, Cancel));
        Assert.True(await reopened.IsNameTakenAsync("PHƯƠNG", Cancel));
        Assert.False(await reopened.IsNameTakenAsync("Kimi", Cancel));
        Assert.Equal("Rồng", (await reopened.FindByIdAsync(rong, Cancel))!.Name);

        // The name it had is anyone's to take.
        await GivenAccountsAsync(1003);
        Assert.NotNull((await reopened.CreateAsync(1003, "Kimi", Builder(1003, "Kimi"), Cancel)).Character);
    }

    [Fact]
    public async Task TheLastOfAnItemGoesWithTheRenameWhereverOnThePageItIs()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);
        var items = (IInventoryStore)store;
        var owned = (await items.GrantAsync(kimi, [Grant(500_001), Grant(500_002), Grant(RenameCard)], GrantedAt, Cancel)).Items;

        var renamed = await items.RenameAsync(kimi, Used(owned[2]), "Phương", UsedAt, Cancel);

        Assert.Equal(RenameOutcome.Renamed, renamed.Outcome);
        Assert.Equal([InventoryKind.Items], renamed.Changed);
        Assert.Equal(owned.Take(2), renamed.Items);
        Assert.Equal(owned.Take(2), await ((IInventoryStore)await ReopenAsync(store)).ReadItemsAsync(kimi, Cancel));
    }

    [Fact]
    public async Task ARenameToANameAnotherCharacterHasOrToTheOneItHasChangesNothingButOneOfItsOwnInOtherCaseIsMade()
    {
        var store = await NewStoreAsync();
        var (kimi, rong) = await TwoCharactersAsync(store);
        var items = (IInventoryStore)store;
        var card = Assert.Single((await items.GrantAsync(kimi, [Grant(RenameCard, quantity: 2)], GrantedAt, Cancel)).Items);

        var refused = new[]
        {
            await items.RenameAsync(kimi, Used(card), "Rồng", UsedAt, Cancel),
            await items.RenameAsync(kimi, Used(card), "RỒNG", UsedAt, Cancel),
            await items.RenameAsync(kimi, Used(card), "Kimi", UsedAt, Cancel),
        };

        Assert.All(refused, result => Assert.Equal((RenameOutcome.NameTaken, 0, 0), (result.Outcome, result.Items.Count, result.Changed.Count)));
        var reopened = await ReopenAsync(store);
        Assert.Equal(("Kimi", "Rồng"), ((await reopened.FindByIdAsync(kimi, Cancel))!.Name, (await reopened.FindByIdAsync(rong, Cancel))!.Name));
        Assert.Equal([card], await ((IInventoryStore)reopened).ReadItemsAsync(kimi, Cancel));

        var recased = await ((IInventoryStore)reopened).RenameAsync(kimi, Used(card), "KIMI", UsedAt, Cancel);

        Assert.Equal(RenameOutcome.Renamed, recased.Outcome);
        reopened = await ReopenAsync(reopened);
        Assert.Equal("KIMI", (await reopened.FindByIdAsync(kimi, Cancel))!.Name);
        Assert.True(await reopened.IsNameTakenAsync("kimi", Cancel));
        Assert.Equal((ushort)1, Assert.Single(await ((IInventoryStore)reopened).ReadItemsAsync(kimi, Cancel)).Details.Quantity);
    }

    [Fact]
    public async Task ARenameWithAnItemNotAsTheClientNamesItOrExpiredChangesNothing()
    {
        var store = await NewStoreAsync();
        var (kimi, rong) = await TwoCharactersAsync(store);
        var items = (IInventoryStore)store;
        var owned = (await items.GrantAsync(kimi, [Grant(RenameCard), Grant(RenameCard, days: 1)], GrantedAt, Cancel)).Items;
        var others = Assert.Single((await items.GrantAsync(rong, [Grant(RenameCard)], GrantedAt, Cancel)).Items);
        var expiresAt = owned[1].Details.ExpiresAt!.Value;

        var refused = new[]
        {
            await items.RenameAsync(kimi, Used(others), "Phương", UsedAt, Cancel),
            await items.RenameAsync(kimi, Used(owned[0]) with { Kind = InventoryKind.Equipment }, "Phương", UsedAt, Cancel),
            await items.RenameAsync(kimi, Used(owned[0]) with { ItemId = RenameCard + 1 }, "Phương", UsedAt, Cancel),
            await items.RenameAsync(kimi, Used(owned[0]) with { ItemUid = others.ItemUid + 1 }, "Phương", UsedAt, Cancel),
            await items.RenameAsync(kimi, Used(owned[1]), "Phương", expiresAt, Cancel),
            await items.RenameAsync(kimi, Used(owned[1]), "Phương", expiresAt.AddDays(3), Cancel),
            await items.RenameAsync(rong + 1, Used(others), "Phương", UsedAt, Cancel),
            await items.RenameAsync(0, Used(others), "Phương", UsedAt, Cancel),
        };

        Assert.Equal(
            [
                RenameOutcome.NotAsSeen, RenameOutcome.NotAsSeen, RenameOutcome.NotAsSeen, RenameOutcome.NotAsSeen,
                RenameOutcome.Expired, RenameOutcome.Expired, RenameOutcome.NoSuchCharacter, RenameOutcome.NoSuchCharacter,
            ],
            refused.Select(result => result.Outcome));
        Assert.All(refused, result => Assert.Equal((0, 0), (result.Items.Count, result.Changed.Count)));
        var reopened = await ReopenAsync(store);
        Assert.Equal(("Kimi", "Rồng"), ((await reopened.FindByIdAsync(kimi, Cancel))!.Name, (await reopened.FindByIdAsync(rong, Cancel))!.Name));
        Assert.Equal(owned, await ((IInventoryStore)reopened).ReadItemsAsync(kimi, Cancel));
        Assert.Equal([others], await ((IInventoryStore)reopened).ReadItemsAsync(rong, Cancel));
        Assert.False(await reopened.IsNameTakenAsync("Phương", Cancel));

        // A moment before it expires, the item is still used.
        var inTime = await ((IInventoryStore)reopened).RenameAsync(kimi, Used(owned[1]), "Phương", expiresAt.AddSeconds(-1), Cancel);
        Assert.Equal(RenameOutcome.Renamed, inTime.Outcome);
        Assert.Equal([owned[0]], inTime.Items);
    }

    [Fact]
    public async Task OfManySimultaneousRenamesToOneNameOnlyOneIsMade()
    {
        var store = await NewStoreAsync();
        var accounts = Enumerable.Range(1001, Contenders).Select(account => (uint)account).ToArray();
        await GivenAccountsAsync(accounts);
        var items = (IInventoryStore)store;
        var cards = new Dictionary<uint, (uint CharacterId, StoredItem Card)>();
        foreach (var account in accounts)
        {
            var characterId = (await store.CreateAsync(account, $"Tay{account}", Builder(account, $"Tay{account}"), Cancel)).Character!.CharacterId;
            cards[account] = (characterId, Assert.Single((await items.GrantAsync(characterId, [Grant(RenameCard)], GrantedAt, Cancel)).Items));
        }

        var results = await Race(async contender =>
            (contender, (await items.RenameAsync(cards[contender].CharacterId, Used(cards[contender].Card), "Phương", UsedAt, Cancel)).Outcome));

        var winner = Assert.Single(results, result => result.Outcome == RenameOutcome.Renamed).contender;
        Assert.All(results.Where(result => result.contender != winner), result => Assert.Equal(RenameOutcome.NameTaken, result.Outcome));
        var reopened = await ReopenAsync(store);
        foreach (var (account, (characterId, card)) in cards)
        {
            Assert.Equal(account == winner ? "Phương" : $"Tay{account}", (await reopened.FindByIdAsync(characterId, Cancel))!.Name);
            Assert.Equal(account == winner ? Array.Empty<StoredItem>() : new[] { card }, await ((IInventoryStore)reopened).ReadItemsAsync(characterId, Cancel));
        }
    }

    [Fact]
    public async Task OfManySimultaneousRenamesWithTheLastOfAnItemOnlyOneIsMade()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);
        var items = (IInventoryStore)store;
        var card = Assert.Single((await items.GrantAsync(kimi, [Grant(RenameCard)], GrantedAt, Cancel)).Items);

        var results = await Race(async contender =>
            (contender, (await items.RenameAsync(kimi, Used(card), $"Tay{contender}", UsedAt, Cancel)).Outcome));

        var winner = Assert.Single(results, result => result.Outcome == RenameOutcome.Renamed).contender;
        Assert.All(results.Where(result => result.contender != winner), result => Assert.Equal(RenameOutcome.NotAsSeen, result.Outcome));
        var reopened = await ReopenAsync(store);
        Assert.Equal($"Tay{winner}", (await reopened.FindByIdAsync(kimi, Cancel))!.Name);
        Assert.Empty(await ((IInventoryStore)reopened).ReadItemsAsync(kimi, Cancel));
    }

    // An item as its owner's client names it to use it.
    private static UsedItem Used(StoredItem item) => new(item.ItemUid, item.Place.Kind, item.Details.ItemId);
}
