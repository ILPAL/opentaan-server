using OpenTaan.GameServer.Inventories;

namespace OpenTaan.Tests.Storage;

public abstract partial class CharacterStoreContract
{
    // An invented item that gives its owner's character soul points.
    private const uint SoulCard = 591_001;

    [Fact]
    public async Task SoulPointsFromAnItemAddUpAndEachUseTakesOneOfItOnceReopened()
    {
        var store = await NewStoreAsync();
        var (kimi, rong) = await TwoCharactersAsync(store);
        var items = (IInventoryStore)store;
        var owned = (await items.GrantAsync(kimi, [Grant(500_001), Grant(SoulCard, quantity: 3)], GrantedAt, Cancel)).Items;
        var before = (await store.FindByIdAsync(kimi, Cancel))!;

        var first = await items.AddSoulPointsAsync(kimi, Used(owned[1]), 600, UsedAt, Cancel);
        var second = await ((IInventoryStore)await ReopenAsync(store)).AddSoulPointsAsync(kimi, Used(owned[1]), 70, UsedAt, Cancel);

        StoredItem[] Left(ushort quantity) => [owned[0], owned[1] with { Details = owned[1].Details with { Quantity = quantity } }];
        Assert.Equal((SoulPointsOutcome.Added, SoulPointsOutcome.Added), (first.Outcome, second.Outcome));
        Assert.Equal(Left(2), first.Items);
        Assert.Equal(Left(1), second.Items);
        Assert.Equal([InventoryKind.Items], first.Changed);
        var reopened = await ReopenAsync(store);
        Assert.Equal(before with { Info = before.Info with { SoulPoints = 670 } }, await reopened.FindByIdAsync(kimi, Cancel));
        Assert.Equal(Left(1), await ((IInventoryStore)reopened).ReadItemsAsync(kimi, Cancel));
        Assert.Equal(0u, (await reopened.FindByIdAsync(rong, Cancel))!.Info.SoulPoints);
    }

    [Fact]
    public async Task SoulPointsFillACharacterToTheLimitAndNotPastItAndTheLastOfAnItemGoes()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);
        var items = (IInventoryStore)store;
        var owned = (await items.GrantAsync(kimi, [Grant(SoulCard), Grant(SoulCard)], GrantedAt, Cancel)).Items;

        var past = await items.AddSoulPointsAsync(kimi, Used(owned[0]), 10_001, UsedAt, Cancel);
        var full = await items.AddSoulPointsAsync(kimi, Used(owned[0]), 10_000, UsedAt, Cancel);
        var more = await items.AddSoulPointsAsync(kimi, Used(owned[1]), 1, UsedAt, Cancel);

        Assert.Equal([SoulPointsOutcome.Full, SoulPointsOutcome.Added, SoulPointsOutcome.Full], new[] { past, full, more }.Select(use => use.Outcome));
        Assert.All([past, more], refused => Assert.Equal((0, 0), (refused.Items.Count, refused.Changed.Count)));
        Assert.Equal([owned[1]], full.Items);
        var reopened = await ReopenAsync(store);
        Assert.Equal(10_000u, (await reopened.FindByIdAsync(kimi, Cancel))!.Info.SoulPoints);
        Assert.Equal([owned[1]], await ((IInventoryStore)reopened).ReadItemsAsync(kimi, Cancel));
    }

    [Fact]
    public async Task SoulPointsFromAnItemNotAsTheClientNamesItOrExpiredAreNotGiven()
    {
        var store = await NewStoreAsync();
        var (kimi, rong) = await TwoCharactersAsync(store);
        var items = (IInventoryStore)store;
        var owned = (await items.GrantAsync(kimi, [Grant(SoulCard), Grant(SoulCard, days: 1)], GrantedAt, Cancel)).Items;
        var others = Assert.Single((await items.GrantAsync(rong, [Grant(SoulCard)], GrantedAt, Cancel)).Items);
        var expiresAt = owned[1].Details.ExpiresAt!.Value;

        var refused = new[]
        {
            await items.AddSoulPointsAsync(kimi, Used(others), 600, UsedAt, Cancel),
            await items.AddSoulPointsAsync(kimi, Used(owned[0]) with { Kind = InventoryKind.Equipment }, 600, UsedAt, Cancel),
            await items.AddSoulPointsAsync(kimi, Used(owned[0]) with { ItemId = SoulCard + 1 }, 600, UsedAt, Cancel),
            await items.AddSoulPointsAsync(kimi, Used(owned[1]), 600, expiresAt, Cancel),
            await items.AddSoulPointsAsync(rong + 1, Used(others), 600, UsedAt, Cancel),
        };

        Assert.Equal(
            [
                SoulPointsOutcome.NotAsSeen, SoulPointsOutcome.NotAsSeen, SoulPointsOutcome.NotAsSeen,
                SoulPointsOutcome.Expired, SoulPointsOutcome.NoSuchCharacter,
            ],
            refused.Select(use => use.Outcome));
        Assert.All(refused, use => Assert.Equal((0, 0), (use.Items.Count, use.Changed.Count)));
        var reopened = await ReopenAsync(store);
        Assert.Equal((0u, 0u),
            ((await reopened.FindByIdAsync(kimi, Cancel))!.Info.SoulPoints, (await reopened.FindByIdAsync(rong, Cancel))!.Info.SoulPoints));
        Assert.Equal(owned, await ((IInventoryStore)reopened).ReadItemsAsync(kimi, Cancel));
        Assert.Equal([others], await ((IInventoryStore)reopened).ReadItemsAsync(rong, Cancel));

        // A moment before it expires, the item is still used.
        var inTime = await ((IInventoryStore)reopened).AddSoulPointsAsync(kimi, Used(owned[1]), 600, expiresAt.AddSeconds(-1), Cancel);
        Assert.Equal(SoulPointsOutcome.Added, inTime.Outcome);
    }

    [Fact]
    public async Task ManySimultaneousUsesForSoulPointsEachTakeOneAndStopAtTheLimit()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);
        var items = (IInventoryStore)store;
        var card = Assert.Single((await items.GrantAsync(kimi, [Grant(SoulCard, quantity: Contenders)], GrantedAt, Cancel)).Items);

        var results = await Race(async _ => (await items.AddSoulPointsAsync(kimi, Used(card), 600, UsedAt, Cancel)).Outcome);

        // Sixteen times 600 fit under the limit, and a seventeenth does not.
        Assert.Equal(16, results.Count(outcome => outcome == SoulPointsOutcome.Added));
        Assert.All(results.Where(outcome => outcome != SoulPointsOutcome.Added), outcome => Assert.Equal(SoulPointsOutcome.Full, outcome));
        var reopened = await ReopenAsync(store);
        Assert.Equal(9_600u, (await reopened.FindByIdAsync(kimi, Cancel))!.Info.SoulPoints);
        Assert.Equal(Contenders - 16, Assert.Single(await ((IInventoryStore)reopened).ReadItemsAsync(kimi, Cancel)).Details.Quantity);
    }

    [Fact]
    public async Task OfManySimultaneousUsesOfTheLastOfAnItemForSoulPointsOnlyOneGivesThem()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);
        var items = (IInventoryStore)store;
        var card = Assert.Single((await items.GrantAsync(kimi, [Grant(SoulCard)], GrantedAt, Cancel)).Items);

        var results = await Race(async _ => (await items.AddSoulPointsAsync(kimi, Used(card), 100, UsedAt, Cancel)).Outcome);

        Assert.Single(results, outcome => outcome == SoulPointsOutcome.Added);
        Assert.All(results.Where(outcome => outcome != SoulPointsOutcome.Added), outcome => Assert.Equal(SoulPointsOutcome.NotAsSeen, outcome));
        var reopened = await ReopenAsync(store);
        Assert.Equal(100u, (await reopened.FindByIdAsync(kimi, Cancel))!.Info.SoulPoints);
        Assert.Empty(await ((IInventoryStore)reopened).ReadItemsAsync(kimi, Cancel));
    }
}
