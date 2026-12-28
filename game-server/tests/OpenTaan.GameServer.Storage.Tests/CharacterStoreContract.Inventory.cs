using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Inventories;
using OpenTaan.GameServer.DataSub;
using OpenTaan.Protocol.Accounts;
using OpenTaan.Protocol.Characters;
using OpenTaan.Protocol.Items;

namespace OpenTaan.Tests.Storage;

public abstract partial class CharacterStoreContract
{
    private static readonly DateTimeOffset GrantedAt = new(2026, 12, 22, 10, 15, 30, 789, TimeSpan.FromHours(7));

    [Fact]
    public async Task ANewCharacterOwnsNoItemsAndLooksAsTheCreatorMadeItOnceReopened()
    {
        var store = await NewStoreAsync();
        await GivenAccountsAsync(1001);
        var created = (await store.CreateAsync(1001, "Kimi", id => NewCharacter(id, 1001, "Kimi", CreatorParts()), Cancel)).Character!;

        var reopened = await ReopenAsync(store);

        Assert.Empty(await ((IInventoryStore)reopened).ReadItemsAsync(created.CharacterId, Cancel));
        Assert.Equal(created, await reopened.FindByIdAsync(created.CharacterId, Cancel));
    }

    [Fact]
    public async Task GrantedItemsTakeTheLowestFreePositionsUnderIdsNoOtherItemSharesOnceReopened()
    {
        var store = await NewStoreAsync();
        var (kimi, rong) = await TwoCharactersAsync(store);
        var items = (IInventoryStore)store;

        var first = await items.GrantAsync(kimi, [Grant(500_001), Grant(500_002, quantity: 6)], GrantedAt, Cancel);
        var other = await items.GrantAsync(rong, [Grant(500_003)], GrantedAt, Cancel);
        var last = await items.GrantAsync(kimi, [Grant(500_004)], GrantedAt, Cancel);

        Assert.Equal((GrantOutcome.Granted, GrantOutcome.Granted, GrantOutcome.Granted), (first.Outcome, other.Outcome, last.Outcome));
        Assert.Equal([InventoryKind.Items], last.Changed);
        var reopened = (IInventoryStore)await ReopenAsync(store);
        var kept = await reopened.ReadItemsAsync(kimi, Cancel);
        Assert.Equal(last.Items, kept);
        Assert.Equal(
            [
                (new ItemPlace(InventoryKind.Items, 0), Details(500_001)),
                (new ItemPlace(InventoryKind.Items, 1), Details(500_002, quantity: 6)),
                (new ItemPlace(InventoryKind.Items, 2), Details(500_004)),
            ],
            kept.Select(item => (item.Place, item.Details)));
        Assert.Equal(first.Items, kept.Take(2));
        Assert.Equal(other.Items, await reopened.ReadItemsAsync(rong, Cancel));
        Assert.Distinct(kept.Concat(other.Items).Select(item => item.ItemUid));
    }

    [Fact]
    public async Task BingoMaterialsAreKeptInTheBingoInventoryAndJoinTheStackOfTheSameItemOnceReopened()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);
        var items = (IInventoryStore)store;

        var first = await items.GrantAsync(kimi, [Grant(520_005, days: 7), Bingo(909, 3)], GrantedAt, Cancel);
        var again = await ((IInventoryStore)await ReopenAsync(store)).GrantAsync(kimi, [Bingo(909, 20), Bingo(906)], GrantedAt, Cancel);

        Assert.Equal([InventoryKind.Items, InventoryKind.Bingo], first.Changed.Order());
        Assert.Equal([InventoryKind.Bingo], again.Changed);
        var kept = await ((IInventoryStore)await ReopenAsync(store)).ReadItemsAsync(kimi, Cancel);
        Assert.Equal(
            [
                (new ItemPlace(InventoryKind.Bingo, 0), new ItemDetails(909, 23, null, 0, 0, 0)),
                (new ItemPlace(InventoryKind.Bingo, 1), new ItemDetails(906, 1, null, 0, 0, 0)),
            ],
            kept.Where(item => item.Place.Kind == InventoryKind.Bingo).Select(item => (item.Place, item.Details)).OrderBy(item => item.Place.Position));
        Assert.Equal(again.Items.OrderBy(item => item.ItemUid), kept.OrderBy(item => item.ItemUid));
    }

    [Fact]
    public async Task AWornItemShowsOverItsCreatorPartAndTheItemWornThereMovesToTheItemsPageOnceReopened()
    {
        var store = await NewStoreAsync();
        await GivenAccountsAsync(1001);
        var parts = CreatorParts();
        var created = (await store.CreateAsync(1001, "Kimi", id => NewCharacter(id, 1001, "Kimi", parts), Cancel)).Character!;
        var items = (IInventoryStore)store;
        await items.GrantAsync(created.CharacterId, [Grant(500_001)], GrantedAt, Cancel);

        var worn = await items.GrantAsync(created.CharacterId, [Grant(510_001, wornAs: 1)], GrantedAt, Cancel);
        var replaced = await items.GrantAsync(created.CharacterId, [Grant(510_002, wornAs: 1)], GrantedAt, Cancel);

        Assert.Equal([InventoryKind.Equipment], worn.Changed);
        Assert.Equal([InventoryKind.Equipment, InventoryKind.Items], replaced.Changed.Order());
        var first = worn.Items.Single(item => item.Place.Kind == InventoryKind.Equipment);
        var second = replaced.Items[0];
        Assert.Equal((new ItemPlace(InventoryKind.Equipment, 1), Details(510_002)), (second.Place, second.Details));
        Assert.DoesNotContain(second.ItemUid, worn.Items.Select(item => item.ItemUid));
        Assert.Equal(
            [worn.Items.Single(item => item.Place.Kind == InventoryKind.Items), first with { Place = new(InventoryKind.Items, 1) }],
            replaced.Items.Skip(1));

        var reopened = await ReopenAsync(store);
        var look = (AppearanceSlot[])parts.Clone();
        look[1] = Details(510_002).AsPart;
        var dressed = created with
        {
            Appearance = Character.AppearanceOf(Gender.Male, created.CharacterId, 1, look),
            Worn = new WornEquipment([new WornItem(510_002, Options: null, ExpiresAt: null)]),
        };
        Assert.Equal(dressed, await reopened.FindByIdAsync(created.CharacterId, Cancel));
        Assert.Equal(dressed, Assert.Single(await reopened.FindByAccountAsync(1001, Cancel)));
        Assert.Equal(replaced.Items, await ((IInventoryStore)reopened).ReadItemsAsync(created.CharacterId, Cancel));
    }

    [Fact]
    public async Task AWornItemStaysInTheLookOfACharacterAMatchLevelsUp()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);
        await ((IInventoryStore)store).GrantAsync(kimi, [Grant(510_001, wornAs: 4)], GrantedAt, Cancel);

        await store.KeepMatchAsync(MatchOf(Guid.NewGuid(), Paid(kimi, 0, won: true, ExperienceCeiling, 0)), Cancel);

        var look = new AppearanceSlot[AppearanceSlot.Count];
        look[4] = Details(510_001).AsPart;
        var found = (await (await ReopenAsync(store)).FindByIdAsync(kimi, Cancel))!;
        Assert.Equal(Character.AppearanceOf(Gender.Male, kimi, 2, look), found.Appearance);
    }

    [Fact]
    public async Task ItemsThatDoNotAllFitAreNotGrantedAtAll()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);
        var items = (IInventoryStore)store;
        var page = InventoryCapacity.Of(InventoryKind.Items);
        Assert.Equal(GrantOutcome.Granted, (await items.GrantAsync(
            kimi, [.. Enumerable.Range(0, page).Select(index => Grant((uint)(500_100 + index)))], GrantedAt, Cancel)).Outcome);
        var full = await items.GrantAsync(kimi, [Grant(510_001, wornAs: 2)], GrantedAt, Cancel);
        Assert.Equal(GrantOutcome.Granted, full.Outcome);

        var refused = new[]
        {
            await items.GrantAsync(kimi, [Grant(510_002, wornAs: 4), Grant(500_999)], GrantedAt, Cancel),
            await items.GrantAsync(kimi, [Grant(510_003, wornAs: 2)], GrantedAt, Cancel),
        };

        Assert.All(refused, result => Assert.Equal((GrantOutcome.InventoryFull, 0, 0), (result.Outcome, result.Items.Count, result.Changed.Count)));
        Assert.Equal(full.Items, await ((IInventoryStore)await ReopenAsync(store)).ReadItemsAsync(kimi, Cancel));
        Assert.Equal(page + 1, full.Items.Count);
    }

    [Fact]
    public async Task AnItemLastsItsDaysFromTheGrantToTheWholeSecondOrNeverExpiresOnceReopened()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);

        await ((IInventoryStore)store).GrantAsync(kimi, [Grant(500_001, days: 7), Grant(510_001, wornAs: 0)], GrantedAt, Cancel);

        var kept = await ((IInventoryStore)await ReopenAsync(store)).ReadItemsAsync(kimi, Cancel);
        Assert.Equal(
            [(DateTimeOffset?)null, new DateTimeOffset(2026, 12, 29, 3, 15, 30, TimeSpan.Zero)],
            kept.Select(item => item.Details.ExpiresAt));
    }

    [Fact]
    public async Task ExpiredItemsGoFromEveryInventoryOfTheirCharacterAtTheMomentTheirExpiryNamesAndTheLookLosesThemOnceReopened()
    {
        var store = await NewStoreAsync();
        await GivenAccountsAsync(1001, 1002);
        var created = (await store.CreateAsync(1001, "Kimi", id => NewCharacter(id, 1001, "Kimi", CreatorParts()), Cancel)).Character!;
        var rong = (await store.CreateAsync(1002, "Rồng", Builder(1002, "Rồng"), Cancel)).Character!.CharacterId;
        var items = (IInventoryStore)store;
        var granted = await items.GrantAsync(created.CharacterId,
            [Grant(510_001, days: 1, wornAs: 1), Grant(500_001, days: 1), Grant(500_002, days: 2), Grant(500_003)], GrantedAt, Cancel);
        var others = await items.GrantAsync(rong, [Grant(500_004, days: 1)], GrantedAt, Cancel);
        var dayOne = new DateTimeOffset(2026, 12, 23, 3, 15, 30, TimeSpan.Zero);

        var early = await items.RemoveExpiredAsync(created.CharacterId, dayOne.AddSeconds(-1), Cancel);
        var expired = await items.RemoveExpiredAsync(created.CharacterId, dayOne, Cancel);
        var again = await items.RemoveExpiredAsync(created.CharacterId, dayOne, Cancel);

        Assert.Empty(early.Removed);
        Assert.Equal(granted.Items, early.Items);
        Assert.Equal(
            [
                (new ItemPlace(InventoryKind.Equipment, 1), 510_001u, (DateTimeOffset?)dayOne),
                (new ItemPlace(InventoryKind.Items, 0), 500_001u, dayOne),
            ],
            expired.Removed.Select(item => (item.Place, item.Details.ItemId, item.Details.ExpiresAt)));
        Assert.Equal([.. granted.Items.Except(expired.Removed)], expired.Items);
        Assert.Equal([InventoryKind.Equipment, InventoryKind.Items], expired.Changed.Order());
        Assert.Empty(again.Removed);
        Assert.Equal(expired.Items, again.Items);

        var reopened = await ReopenAsync(store);
        Assert.Equal(expired.Items, await ((IInventoryStore)reopened).ReadItemsAsync(created.CharacterId, Cancel));
        Assert.Equal(others.Items, await ((IInventoryStore)reopened).ReadItemsAsync(rong, Cancel));
        Assert.Equal(created, await reopened.FindByIdAsync(created.CharacterId, Cancel));
    }

    [Fact]
    public async Task ADeletedCharactersItemsGoWithItAndNoCharacterCanBeGrantedAnyOrLoseAny()
    {
        var store = await NewStoreAsync();
        var (kimi, rong) = await TwoCharactersAsync(store);
        var items = (IInventoryStore)store;
        await items.GrantAsync(kimi, [Grant(500_001), Grant(510_001, wornAs: 3)], GrantedAt, Cancel);
        var kept = await items.GrantAsync(rong, [Grant(500_002)], GrantedAt, Cancel);

        Assert.True(await store.DeleteAsync(1001, kimi, Cancel));

        var reopened = (IInventoryStore)await ReopenAsync(store);
        Assert.Empty(await reopened.ReadItemsAsync(kimi, Cancel));
        Assert.Equal(kept.Items, await reopened.ReadItemsAsync(rong, Cancel));
        foreach (var nobody in new[] { kimi, rong + 1, 0u })
        {
            var refused = await reopened.GrantAsync(nobody, [Grant(500_003)], GrantedAt, Cancel);
            Assert.Equal((GrantOutcome.NoSuchCharacter, 0, 0), (refused.Outcome, refused.Items.Count, refused.Changed.Count));
            var expired = await reopened.RemoveExpiredAsync(nobody, DateTimeOffset.MaxValue, Cancel);
            Assert.Equal((0, 0), (expired.Removed.Count, expired.Items.Count));
            Assert.Empty(await reopened.ReadItemsAsync(nobody, Cancel));
        }
    }

    [Fact]
    public async Task OfManySimultaneousGrantsToOneCharacterNoTwoShareAPosition()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);
        var items = (IInventoryStore)store;

        var results = await Race(async contender => await items.GrantAsync(kimi, [Grant(contender)], GrantedAt, Cancel));

        Assert.All(results, result => Assert.Equal(GrantOutcome.Granted, result.Outcome));
        var kept = await ((IInventoryStore)await ReopenAsync(store)).ReadItemsAsync(kimi, Cancel);
        Assert.Equal(Enumerable.Range(0, Contenders), kept.Select(item => (int)item.Place.Position));
        Assert.Distinct(kept.Select(item => item.Details.ItemId));
        Assert.Distinct(kept.Select(item => item.ItemUid));
    }

    [Fact]
    public async Task ItemsMovedOnAPageAndOnAndOffTheEquipmentSwapWithWhatIsThereAndTheLookFollowsOnceReopened()
    {
        var store = await NewStoreAsync();
        await GivenAccountsAsync(1001);
        var parts = CreatorParts();
        var created = (await store.CreateAsync(1001, "Kimi", id => NewCharacter(id, 1001, "Kimi", parts), Cancel)).Character!;
        var kimi = created.CharacterId;
        var items = (IInventoryStore)store;
        var granted = (await items.GrantAsync(kimi, [Grant(510_001, wornAs: 1), Grant(500_001), Grant(510_002)], GrantedAt, Cancel)).Items;
        var (worn, first, second) = (granted[0], granted[1], granted[2]);

        var putOn = await items.MoveAsync(kimi, Seen(second), worn.Place, 510_001, Cancel);
        var swapped = await items.MoveAsync(kimi, Seen(first), second.Place, 510_001, Cancel);
        var moved = await items.MoveAsync(kimi, Seen(first with { Place = second.Place }), new(InventoryKind.Items, 79), 0, Cancel);

        Assert.Equal((ChangeOutcome.Done, ChangeOutcome.Done, ChangeOutcome.Done), (putOn.Outcome, swapped.Outcome, moved.Outcome));
        Assert.Equal([InventoryKind.Equipment, InventoryKind.Items], putOn.Changed.Order());
        Assert.Equal([InventoryKind.Items], swapped.Changed);
        Assert.Equal(
            [
                second with { Place = worn.Place },
                worn with { Place = first.Place },
                first with { Place = new(InventoryKind.Items, 79) },
            ],
            moved.Items);
        var reopened = await ReopenAsync(store);
        Assert.Equal(moved.Items, await ((IInventoryStore)reopened).ReadItemsAsync(kimi, Cancel));
        var look = (AppearanceSlot[])parts.Clone();
        look[1] = second.Details.AsPart;
        var dressed = created with
        {
            Appearance = Character.AppearanceOf(Gender.Male, kimi, 1, look),
            Worn = new WornEquipment([new WornItem(510_002, Options: null, ExpiresAt: null)]),
        };
        Assert.Equal(dressed, await reopened.FindByIdAsync(kimi, Cancel));
        Assert.Equal(dressed, Assert.Single(await reopened.FindByAccountAsync(1001, Cancel)));
    }

    [Fact]
    public async Task AnItemTakenOffAfterAMatchIsKeptShowsTheCreatorsPartAgainOnceReopened()
    {
        var store = await NewStoreAsync();
        await GivenAccountsAsync(1001);
        var parts = CreatorParts();
        var kimi = (await store.CreateAsync(1001, "Kimi", id => NewCharacter(id, 1001, "Kimi", parts), Cancel)).Character!.CharacterId;
        var items = (IInventoryStore)store;
        var worn = Assert.Single((await items.GrantAsync(kimi, [Grant(510_001, wornAs: 1)], GrantedAt, Cancel)).Items);
        await store.KeepMatchAsync(MatchOf(Guid.NewGuid(), Paid(kimi, 0, won: true, ExperienceCeiling, 0)), Cancel);

        var takenOff = await items.MoveAsync(kimi, Seen(worn), new(InventoryKind.Items, 0), 0, Cancel);

        Assert.Equal(ChangeOutcome.Done, takenOff.Outcome);
        Assert.Equal([InventoryKind.Equipment, InventoryKind.Items], takenOff.Changed.Order());
        var found = (await (await ReopenAsync(store)).FindByIdAsync(kimi, Cancel))!;
        Assert.Equal(Character.AppearanceOf(Gender.Male, kimi, 2, parts), found.Appearance);
    }

    [Fact]
    public async Task ADroppedStackGoesWholeAndAWornOneLeavesTheLookOnceReopened()
    {
        var store = await NewStoreAsync();
        await GivenAccountsAsync(1001);
        var parts = CreatorParts();
        var created = (await store.CreateAsync(1001, "Kimi", id => NewCharacter(id, 1001, "Kimi", parts), Cancel)).Character!;
        var kimi = created.CharacterId;
        var items = (IInventoryStore)store;
        var granted = (await items.GrantAsync(kimi, [Grant(510_001, wornAs: 1), Grant(530_001, quantity: 12), Grant(500_001)], GrantedAt, Cancel)).Items;

        var stack = await items.DropAsync(kimi, Seen(granted[1]), Cancel);
        var worn = await items.DropAsync(kimi, Seen(granted[0]), Cancel);

        Assert.Equal((ChangeOutcome.Done, ChangeOutcome.Done), (stack.Outcome, worn.Outcome));
        Assert.Equal([InventoryKind.Items], stack.Changed);
        Assert.Equal([InventoryKind.Equipment], worn.Changed);
        Assert.Equal([granted[2]], worn.Items);
        var reopened = await ReopenAsync(store);
        Assert.Equal([granted[2]], await ((IInventoryStore)reopened).ReadItemsAsync(kimi, Cancel));
        Assert.Equal(created, await reopened.FindByIdAsync(kimi, Cancel));
    }

    [Fact]
    public async Task AMoveOrDropOfItemsNotAsTheirOwnersClientSeesThemChangesNothing()
    {
        var store = await NewStoreAsync();
        var (kimi, rong) = await TwoCharactersAsync(store);
        var items = (IInventoryStore)store;
        var owned = (await items.GrantAsync(kimi, [Grant(500_001), Grant(510_001, wornAs: 3)], GrantedAt, Cancel)).Items;
        var others = Assert.Single((await items.GrantAsync(rong, [Grant(500_002)], GrantedAt, Cancel)).Items);
        var free = new ItemPlace(InventoryKind.Items, 5);

        var refused = new[]
        {
            await items.MoveAsync(kimi, Seen(others), free, 0, Cancel),
            await items.MoveAsync(kimi, Seen(owned[0]) with { Place = free }, new(InventoryKind.Items, 6), 0, Cancel),
            await items.MoveAsync(kimi, Seen(owned[0]) with { ItemId = 500_009 }, free, 0, Cancel),
            await items.MoveAsync(kimi, Seen(owned[0]), owned[1].Place, 0, Cancel),
            await items.MoveAsync(kimi, Seen(owned[1]), free, 500_002, Cancel),
            await items.DropAsync(kimi, Seen(others), Cancel),
            await items.DropAsync(kimi, Seen(owned[0]) with { ItemId = 500_009 }, Cancel),
        };

        Assert.All(refused, result => Assert.Equal((ChangeOutcome.NotAsSeen, 0, 0), (result.Outcome, result.Items.Count, result.Changed.Count)));
        var reopened = (IInventoryStore)await ReopenAsync(store);
        Assert.Equal(owned, await reopened.ReadItemsAsync(kimi, Cancel));
        Assert.Equal([others], await reopened.ReadItemsAsync(rong, Cancel));
        foreach (var nobody in new[] { rong + 1, 0u })
        {
            var moved = await reopened.MoveAsync(nobody, Seen(others), free, 0, Cancel);
            var dropped = await reopened.DropAsync(nobody, Seen(others), Cancel);
            Assert.Equal((ChangeOutcome.NoSuchCharacter, 0), (moved.Outcome, moved.Items.Count));
            Assert.Equal((ChangeOutcome.NoSuchCharacter, 0), (dropped.Outcome, dropped.Items.Count));
        }
    }

    [Fact]
    public async Task OfManySimultaneousMovesIntoOneFreePlaceOnlyOneIsMade()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);
        var items = (IInventoryStore)store;
        var owned = (await items.GrantAsync(kimi, [.. Enumerable.Range(0, Contenders).Select(index => Grant((uint)(500_100 + index)))],
            GrantedAt, Cancel)).Items;
        var free = new ItemPlace(InventoryKind.Items, 79);

        var results = await Race(async contender => await items.MoveAsync(kimi, Seen(owned[(int)contender - 1001]), free, 0, Cancel));

        Assert.Equal(1, results.Count(result => result.Outcome == ChangeOutcome.Done));
        Assert.All(results.Where(result => result.Outcome != ChangeOutcome.Done), result => Assert.Equal(ChangeOutcome.NotAsSeen, result.Outcome));
        var kept = await ((IInventoryStore)await ReopenAsync(store)).ReadItemsAsync(kimi, Cancel);
        Assert.Equal(Contenders, kept.Count);
        Assert.Equal(free, kept[^1].Place);
        Assert.Distinct(kept.Select(item => item.Place));
    }

    // Parts a character creator could have chosen, one of them colour alone.
    private static AppearanceSlot[] CreatorParts()
    {
        var parts = new AppearanceSlot[AppearanceSlot.Count];
        parts[1] = new AppearanceSlot(110_001, 3, 0, 7);
        parts[3] = new AppearanceSlot(130_002, 0, 0, 0);
        parts[8] = new AppearanceSlot(0, 9, 0, 0);
        return parts;
    }

    [Fact]
    public async Task AnItemWornAsAPartItIsNotMadeForIsKeptAndShownButGivesNothing()
    {
        ItemTable = new ItemTable([new ItemDefinition(510_001, (ItemType)12), new ItemDefinition(524_001, (ItemType)24), new ItemDefinition(500_001, (ItemType)28)]);
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);
        var bracelet = new OptionList([new ItemOption(100, 5)]);

        // A hat as itself and as glasses, a bracelet as itself and as a ring, one that is not
        // worn at all, and one the table does not have.
        var granted = await ((IInventoryStore)store).GrantAsync(kimi,
            [
                Grant(510_001, wornAs: 2), Grant(510_001, wornAs: 4), Grant(500_001, wornAs: 5), Grant(510_002, wornAs: 7),
                Grant(524_001, wornAs: 13) with { Options = bracelet }, Grant(524_001, wornAs: 14) with { Options = bracelet },
            ],
            GrantedAt, Cancel);

        var reopened = await ReopenAsync(store);
        var character = (await reopened.FindByIdAsync(kimi, Cancel))!;
        Assert.Equal(new WornEquipment([new WornItem(510_001, null, null), new WornItem(524_001, bracelet, null)]), character.Worn);
        Assert.Equal([510_001u, 510_001, 500_001, 510_002, 524_001, 524_001], new[] { 2, 4, 5, 7, 13, 14 }.Select(part => character.Appearance.Slots[part].ItemId));
        Assert.Equal(granted.Items, await ((IInventoryStore)reopened).ReadItemsAsync(kimi, Cancel));
        Assert.Equal(character, Assert.Single(await reopened.FindByAccountAsync(character.AccountId, Cancel)));
    }

    [Fact]
    public async Task AnItemsAbilitiesStayWithItWhereverItIsAndItsWearerHasThemOnceReopened()
    {
        var store = await NewStoreAsync();
        var (kimi, rong) = await TwoCharactersAsync(store);
        var items = (IInventoryStore)store;
        var ring = new OptionList([new ItemOption(7, 24.75f), new ItemOption(255, -0.013f)]);
        var hat = new OptionList([new ItemOption(0, 1)]);

        var granted = await items.GrantAsync(kimi,
            [
                Grant(525_001, days: 1, wornAs: 14) with { Options = ring }, Grant(510_001, wornAs: 1) with { Options = hat },
                Grant(510_002, wornAs: 2), Grant(525_001) with { Options = OptionList.Empty },
            ],
            GrantedAt, Cancel);

        var reopened = await ReopenAsync(store);
        Assert.Equal([hat, null, ring, OptionList.Empty], granted.Items.Select(item => item.Details.Options));
        Assert.Equal(granted.Items, await ((IInventoryStore)reopened).ReadItemsAsync(kimi, Cancel));
        Assert.Equal(new OptionList([.. hat.Options, .. ring.Options]), (await reopened.FindByIdAsync(kimi, Cancel))!.WornOptions);
        Assert.Equal(
            new WornEquipment([new WornItem(510_001, hat, null), new WornItem(510_002, null, null), new WornItem(525_001, ring, granted.Items[2].Details.ExpiresAt!.Value)]),
            (await reopened.FindByIdAsync(kimi, Cancel))!.Worn);
        Assert.Equal(WornEquipment.None, (await reopened.FindByIdAsync(rong, Cancel))!.Worn);
        Assert.Equal(OptionList.Empty, (await reopened.FindByIdAsync(rong, Cancel))!.WornOptions);
        var wearer = Assert.Single(await reopened.FindByAccountAsync((await reopened.FindByIdAsync(kimi, Cancel))!.AccountId, Cancel));
        Assert.Equal(wearer.WornOptions, wearer.Worn.OptionsAt(GrantedAt.AddHours(23)));
        Assert.Equal(hat, wearer.Worn.OptionsAt(GrantedAt.AddDays(1).AddSeconds(1)));

        await items.MoveAsync(kimi, Seen(granted.Items[0]), new ItemPlace(InventoryKind.Items, 9), 0, Cancel);
        Assert.Equal(ring, (await reopened.FindByIdAsync(kimi, Cancel))!.WornOptions);
        Assert.Equal(hat, (await items.ReadItemsAsync(kimi, Cancel))[^1].Details.Options);
        var expired = await items.RemoveExpiredAsync(kimi, GrantedAt.AddDays(2), Cancel);
        Assert.Equal(ring, Assert.Single(expired.Removed).Details.Options);
        var left = (await reopened.FindByIdAsync(kimi, Cancel))!;
        Assert.Equal((OptionList.Empty, new WornEquipment([new WornItem(510_002, null, null)])), (left.WornOptions, left.Worn));
    }

    [Fact]
    public async Task OnlyAnItemOfTheCharacterWithNoAbilitiesIsGivenThemAndOnlyOnceHoweverManyTryOnceReopened()
    {
        var store = await NewStoreAsync();
        var (kimi, rong) = await TwoCharactersAsync(store);
        var items = (IInventoryStore)store;
        var had = new OptionList([new ItemOption(7, 5)]);
        var owned = (await items.GrantAsync(kimi, [Grant(525_001), Grant(525_001) with { Options = had }, Grant(525_001)], GrantedAt, Cancel)).Items;
        var other = Assert.Single((await items.GrantAsync(rong, [Grant(525_001)], GrantedAt, Cancel)).Items);

        var given = await Race(value => items.GiveOptionsAsync(kimi,
            new[] { owned[0], owned[1], other }.ToDictionary(item => item.ItemUid, _ => new OptionList([new ItemOption(9, value)])), Cancel).AsTask());

        var kept = await ((IInventoryStore)await ReopenAsync(store)).ReadItemsAsync(kimi, Cancel);
        Assert.Equal(9, Assert.Single(kept[0].Details.Options!.Options).Type);
        Assert.Equal([had, null], kept.Skip(1).Select(item => item.Details.Options));
        Assert.All(given, seen => Assert.Equal(kept, seen));
        Assert.Equal([other], await items.ReadItemsAsync(rong, Cancel));
        Assert.Empty(await items.GiveOptionsAsync(999_999, new Dictionary<ulong, OptionList> { [owned[2].ItemUid] = had }, Cancel));
    }

    private static ItemGrant Grant(uint itemId, ushort quantity = 1, ushort? days = null, byte? wornAs = null) =>
        new(itemId, quantity, days, wornAs, (ushort)(itemId % 9), 2, 3);

    private static ItemGrant Bingo(uint itemId, ushort quantity = 1) => new(itemId, quantity, null, null, 0, 0, 0, InventoryKind.Bingo);

    // What a grant of the same item gives, with no expiry.
    private static ItemDetails Details(uint itemId, ushort quantity = 1) => new(itemId, quantity, null, (ushort)(itemId % 9), 2, 3);

    // An item as its owner's client shows it.
    private static SeenItem Seen(StoredItem item) => new(item.ItemUid, item.Place, item.Details.ItemId);
}
