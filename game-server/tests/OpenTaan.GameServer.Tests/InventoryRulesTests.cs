using OpenTaan.GameServer.Inventories;
using OpenTaan.Protocol.Characters;

namespace OpenTaan.Tests.GameServer;

/// <summary>
/// Where granted items go, what using one leaves, and how what a character wears changes
/// its look: the rules both stores apply. Every value here is invented.
/// </summary>
public sealed class InventoryRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 10, 15, 30, 789, TimeSpan.FromHours(7));

    [Fact]
    public void ItemsNotWornTakeTheLowestFreeItemPositionsInTheOrderGranted()
    {
        StoredItem[] owned = [Owned(41, InventoryKind.Items, 0, 500_001), Owned(42, InventoryKind.Items, 2, 500_002)];

        var placement = InventoryRules.Place(owned, [Grant(500_003), Grant(500_004, quantity: 6), Grant(500_005)], Now)!;

        Assert.Equal(
            [
                new NewItem(new(InventoryKind.Items, 1), Details(500_003)),
                new NewItem(new(InventoryKind.Items, 3), Details(500_004, quantity: 6)),
                new NewItem(new(InventoryKind.Items, 4), Details(500_005)),
            ],
            placement.Added);
        Assert.Empty(placement.Moved);
        Assert.Equal([InventoryKind.Items], placement.Changed);
    }

    [Fact]
    public void AWornItemTakesItsPartAndTheItemWornThereMovesToTheLowestFreeItemPosition()
    {
        StoredItem[] owned =
        [
            Owned(41, InventoryKind.Equipment, 3, 510_001),
            Owned(42, InventoryKind.Items, 0, 500_001),
            Owned(43, InventoryKind.Equipment, 5, 510_002),
        ];

        var placement = InventoryRules.Place(owned, [Grant(510_003, wornAs: 3)], Now)!;

        Assert.Equal([new NewItem(new(InventoryKind.Equipment, 3), Details(510_003))], placement.Added);
        Assert.Equal([new ItemMove(41, new(InventoryKind.Items, 1))], placement.Moved);
        Assert.Equal([InventoryKind.Equipment, InventoryKind.Items], placement.Changed.Order());
    }

    [Fact]
    public void AWornItemForAnEmptyPartMovesNothing()
    {
        StoredItem[] owned = [Owned(41, InventoryKind.Equipment, 3, 510_001)];

        var placement = InventoryRules.Place(owned, [Grant(510_002, wornAs: 15)], Now)!;

        Assert.Equal([new NewItem(new(InventoryKind.Equipment, 15), Details(510_002))], placement.Added);
        Assert.Empty(placement.Moved);
        Assert.Equal([InventoryKind.Equipment], placement.Changed);
    }

    [Fact]
    public void OfTwoItemsGrantedForOnePartTheSecondIsWornAndTheFirstGoesToTheItemsPage()
    {
        var placement = InventoryRules.Place([], [Grant(510_001, wornAs: 7), Grant(510_002, wornAs: 7)], Now)!;

        Assert.Equal(
            [
                new NewItem(new(InventoryKind.Items, 0), Details(510_001)),
                new NewItem(new(InventoryKind.Equipment, 7), Details(510_002)),
            ],
            placement.Added.OrderBy(item => item.Place.Kind == InventoryKind.Equipment));
        Assert.Empty(placement.Moved);
        Assert.Equal([InventoryKind.Equipment, InventoryKind.Items], placement.Changed.Order());
    }

    [Fact]
    public void ItemsThatDoNotAllFitArePlacedNotAtAll()
    {
        var owned = FullItemsPage();

        Assert.Null(InventoryRules.Place(owned, [Grant(510_001, wornAs: 2), Grant(500_999)], Now));
        Assert.Null(InventoryRules.Place([.. owned, Owned(99, InventoryKind.Equipment, 2, 510_001)], [Grant(510_002, wornAs: 2)], Now));
    }

    [Fact]
    public void AWornItemForAnEmptyPartFitsWhenTheItemsPageIsFull()
    {
        var placement = InventoryRules.Place(FullItemsPage(), [Grant(510_001, wornAs: 2)], Now)!;

        Assert.Equal([new NewItem(new(InventoryKind.Equipment, 2), Details(510_001))], placement.Added);
    }

    [Fact]
    public void AnItemLastsItsDaysFromTheGrantToTheWholeSecondOrNeverExpires()
    {
        var placement = InventoryRules.Place([], [Grant(500_001, days: 7), Grant(500_002)], Now)!;

        Assert.Equal(new DateTimeOffset(2026, 12, 29, 3, 15, 30, TimeSpan.Zero), placement.Added[0].Details.ExpiresAt);
        Assert.Null(placement.Added[1].Details.ExpiresAt);
    }

    [Theory]
    [InlineData(0u, 1, null, null)]
    [InlineData(500_001u, 0, null, null)]
    [InlineData(500_001u, 1, (ushort)0, null)]
    [InlineData(500_001u, 1, null, (byte)AppearanceSlot.Count)]
    public void AGrantNoInventoryCanHoldIsRefused(uint itemId, ushort quantity, ushort? days, byte? wornAs)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => InventoryRules.Place([], [new ItemGrant(itemId, quantity, days, wornAs, 1, 2, 3)], Now));
    }

    [Fact]
    public void ABingoMaterialTakesTheLowestFreeBingoPositionWhateverThePagesHold()
    {
        var owned = FullItemsPage().Append(Owned(41, InventoryKind.Bingo, 0, 906)).ToArray();

        var placement = InventoryRules.Place(owned, [Bingo(907, 3), Bingo(909)], Now)!;

        Assert.Equal(
            [
                new NewItem(new(InventoryKind.Bingo, 1), new ItemDetails(907, 3, null, 0, 0, 0)),
                new NewItem(new(InventoryKind.Bingo, 2), new ItemDetails(909, 1, null, 0, 0, 0)),
            ],
            placement.Added);
        Assert.Equal([InventoryKind.Bingo], placement.Changed);
    }

    [Fact]
    public void ABingoMaterialJoinsTheStackOfTheSameItemHoweverFewAreGiven()
    {
        StoredItem[] owned = [new(41, new ItemPlace(InventoryKind.Bingo, 4), new ItemDetails(906, 10, null, 0, 0, 0))];

        var placement = InventoryRules.Place(owned, [Bingo(906), Bingo(906, 2)], Now)!;

        Assert.Empty(placement.Added);
        Assert.Equal([new ItemMerge(41, 13)], placement.Merged);
        Assert.Equal([InventoryKind.Bingo], placement.Changed);
    }

    [Fact]
    public void AnItemAndTheBingoMaterialGivenWithItGoToTheirOwnInventories()
    {
        var placement = InventoryRules.Place([], [Grant(520_005, days: 7), Bingo(909, 3)], Now)!;

        Assert.Equal([new(InventoryKind.Items, 0), new(InventoryKind.Bingo, 0)], placement.Added.Select(item => item.Place));
        Assert.Equal([InventoryKind.Items, InventoryKind.Bingo], placement.Changed.Order());
    }

    [Fact]
    public void ABingoMaterialWhoseStackHasNoRoomForItInSixteenBitsDoesNotFit()
    {
        StoredItem[] owned = [new(41, new ItemPlace(InventoryKind.Bingo, 0), new ItemDetails(906, ushort.MaxValue - 2, null, 0, 0, 0))];

        Assert.NotNull(InventoryRules.Place(owned, [Bingo(906, 2)], Now));
        Assert.Null(InventoryRules.Place(owned, [Bingo(906, 3)], Now));
    }

    [Fact]
    public void ABingoMaterialDoesNotFitAFullBingoInventory()
    {
        StoredItem[] owned =
        [.. Enumerable.Range(0, InventoryCapacity.Of(InventoryKind.Bingo))
            .Select(position => new StoredItem((ulong)(100 + position), new ItemPlace(InventoryKind.Bingo, (byte)position), new ItemDetails((uint)(600_000 + position), 1, null, 0, 0, 0)))];

        Assert.Equal(256, owned.Length);
        Assert.Null(InventoryRules.Place(owned, [Bingo(906)], Now));
        Assert.NotNull(InventoryRules.Place(owned, [Bingo(600_000)], Now));
    }

    [Theory]
    [InlineData((ushort)7, null, InventoryKind.Bingo)]
    [InlineData(null, (byte)3, InventoryKind.Bingo)]
    [InlineData(null, null, InventoryKind.Equipment)]
    public void ABingoMaterialThatExpiresOrIsWornOrAGrantIntoTheEquipmentIsRefused(ushort? days, byte? wornAs, InventoryKind into)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => InventoryRules.Place([], [new ItemGrant(906, 1, days, wornAs, 0, 0, 0, into)], Now));
    }

    [Fact]
    public void AnItemThatWouldOutlastTheClientsCalendarIsRefused()
    {
        var late = new DateTimeOffset(2079, 5, 30, 0, 0, 0, TimeSpan.Zero);

        Assert.NotNull(InventoryRules.Place([], [Grant(500_001, days: 1)], late));
        Assert.Throws<ArgumentOutOfRangeException>(() => InventoryRules.Place([], [Grant(500_001, days: 2)], late));
    }

    [Fact]
    public void TheLookIsTheCreatorsPartsWithEachWornItemOverItsPart()
    {
        var creator = new AppearanceSlot[AppearanceSlot.Count];
        creator[1] = new AppearanceSlot(110_001, 3, 0, 7);
        creator[3] = new AppearanceSlot(130_002, 0, 0, 0);
        creator[8] = new AppearanceSlot(0, 9, 0, 0);
        StoredItem[] owned =
        [
            Owned(41, InventoryKind.Equipment, 3, 510_001),
            Owned(42, InventoryKind.Items, 1, 500_001),
            Owned(43, InventoryKind.Equipment, 12, 510_002),
        ];

        var look = InventoryRules.Look(creator, InventoryRules.Equipment(owned));

        var expected = (AppearanceSlot[])creator.Clone();
        expected[3] = Details(510_001).AsPart;
        expected[12] = Details(510_002).AsPart;
        Assert.Equal(expected, look);
        Assert.Equal(new AppearanceSlot(510_001, 7, 2, 3), look[3]);
    }

    [Fact]
    public void ACharacterWearingNothingLooksAsTheCreatorMadeIt()
    {
        var creator = new AppearanceSlot[AppearanceSlot.Count];
        creator[5] = new AppearanceSlot(150_003, 2, 0, 0);

        Assert.Equal(creator, InventoryRules.Look(creator, InventoryRules.Equipment([Owned(42, InventoryKind.Items, 5, 500_001)])));
    }

    [Fact]
    public void ItemsGivenSeveralAtATimeJoinTheLowestStackOfTheSameItemThatNeverExpires()
    {
        StoredItem[] owned =
        [
            Owned(41, InventoryKind.Items, 0, 530_002, quantity: 4),
            Owned(42, InventoryKind.Items, 3, 530_001, quantity: 10),
            Owned(43, InventoryKind.Items, 1, 530_001, quantity: 3),
        ];

        var placement = InventoryRules.Place(owned, [Grant(530_001, quantity: 5)], Now)!;

        Assert.Empty(placement.Added);
        Assert.Empty(placement.Moved);
        Assert.Equal([new ItemMerge(43, 8)], placement.Merged);
        Assert.Equal([InventoryKind.Items], placement.Changed);
    }

    [Fact]
    public void ItemsGivenTogetherThatStackMakeOneStack()
    {
        var placement = InventoryRules.Place([], [Grant(530_001, quantity: 5), Grant(530_001, quantity: 2)], Now)!;

        Assert.Equal([new NewItem(new(InventoryKind.Items, 0), Details(530_001, quantity: 7))], placement.Added);
        Assert.Empty(placement.Merged);
    }

    [Fact]
    public void ItemsThatExpireNeverStackEvenWhenTheyExpireTogether()
    {
        var placement = InventoryRules.Place([], [Grant(530_001, quantity: 5, days: 7), Grant(530_001, quantity: 2, days: 7)], Now)!;

        Assert.Equal([5, 2], placement.Added.Select(item => (int)item.Details.Quantity));
        Assert.Single(placement.Added.Select(item => item.Details.ExpiresAt).Distinct());
        Assert.Empty(placement.Merged);
    }

    [Fact]
    public void AnItemThatDoesNotStackTakesAPositionOfItsOwn()
    {
        var stack = Owned(41, InventoryKind.Items, 0, 530_001, quantity: 3);
        (StoredItem Owned, ItemGrant Grant)[] apart =
        [
            (stack, Grant(530_001)),
            (stack, Grant(530_001, quantity: 5, days: 7)),
            (stack, Grant(530_001, quantity: 5) with { Variant2 = 9 }),
            (stack with { Details = stack.Details with { ExpiresAt = Now.AddDays(1) } }, Grant(530_001, quantity: 5)),
            (stack with { Details = stack.Details with { Quantity = ushort.MaxValue - 4 } }, Grant(530_001, quantity: 5)),
            (stack with { Place = new(InventoryKind.Equipment, 0) }, Grant(530_001, quantity: 5)),
        ];

        foreach (var (owned, grant) in apart)
        {
            var placement = InventoryRules.Place([owned], [grant], Now)!;

            Assert.Empty(placement.Merged);
            Assert.Equal(new ItemPlace(InventoryKind.Items, (byte)(owned.Place.Kind == InventoryKind.Items ? 1 : 0)), Assert.Single(placement.Added).Place);
        }
    }

    [Fact]
    public void AnItemMovedToAFreePlaceOnItsPageGoesThereAlone()
    {
        StoredItem[] owned = [Owned(41, InventoryKind.Items, 0, 500_001), Owned(42, InventoryKind.Items, 1, 500_002)];

        var placement = InventoryRules.Move(owned, Seen(owned[0]), new(InventoryKind.Items, 79), 0)!;

        Assert.Equal([new ItemMove(41, new(InventoryKind.Items, 79))], placement.Moved);
        Assert.Equal((0, 0), (placement.Added.Count, placement.Merged.Count));
        Assert.Equal([InventoryKind.Items], placement.Changed);
    }

    [Fact]
    public void AnItemMovedOntoAnotherSwapsPlacesWithItEvenWhenTheyAreOneItem()
    {
        StoredItem[] owned = [Owned(41, InventoryKind.Items, 2, 530_001, quantity: 4), Owned(42, InventoryKind.Items, 6, 530_001, quantity: 9)];

        var placement = InventoryRules.Move(owned, Seen(owned[1]), new(InventoryKind.Items, 2), 530_001)!;

        Assert.Equal([new ItemMove(41, new(InventoryKind.Items, 6)), new ItemMove(42, new(InventoryKind.Items, 2))], placement.Moved);
        Assert.Empty(placement.Merged);
        Assert.Equal([InventoryKind.Items], placement.Changed);
    }

    [Fact]
    public void AnItemPutOnTakesItsPartAndTheItemWornThereTakesItsPlaceOnThePage()
    {
        StoredItem[] owned = [Owned(41, InventoryKind.Equipment, 4, 510_001), Owned(42, InventoryKind.Items, 7, 510_002)];

        var worn = InventoryRules.Move(owned, Seen(owned[1]), new(InventoryKind.Equipment, 4), 510_001)!;
        var wornAlone = InventoryRules.Move(owned, Seen(owned[1]), new(InventoryKind.Equipment, 5), 0)!;

        Assert.Equal([new ItemMove(41, new(InventoryKind.Items, 7)), new ItemMove(42, new(InventoryKind.Equipment, 4))], worn.Moved);
        Assert.Equal([InventoryKind.Equipment, InventoryKind.Items], worn.Changed.Order());
        Assert.Equal([new ItemMove(42, new(InventoryKind.Equipment, 5))], wornAlone.Moved);
        Assert.Equal([InventoryKind.Equipment, InventoryKind.Items], wornAlone.Changed.Order());
    }

    [Fact]
    public void APlaceIsOfOneInventorySoAPartIsFreeWhateverThePageHoldsAtItsNumber()
    {
        StoredItem[] owned = [Owned(41, InventoryKind.Items, 3, 500_001), Owned(42, InventoryKind.Items, 9, 510_001)];

        var placement = InventoryRules.Move(owned, Seen(owned[1]), new(InventoryKind.Equipment, 3), 0)!;

        Assert.Equal([new ItemMove(42, new(InventoryKind.Equipment, 3))], placement.Moved);
        Assert.Null(InventoryRules.Move(owned, Seen(owned[1]), new(InventoryKind.Equipment, 3), 500_001));
    }

    [Fact]
    public void AnItemTakenOffChangesTheEquipmentItLeavesAsWellAsThePageItGoesTo()
    {
        StoredItem[] owned = [Owned(41, InventoryKind.Equipment, 4, 510_001), Owned(42, InventoryKind.Items, 0, 500_001)];

        var placement = InventoryRules.Move(owned, Seen(owned[0]), new(InventoryKind.Items, 1), 0)!;

        Assert.Equal([new ItemMove(41, new(InventoryKind.Items, 1))], placement.Moved);
        Assert.Empty(placement.Added);
        Assert.Equal([InventoryKind.Equipment, InventoryKind.Items], placement.Changed.Order());
    }

    [Fact]
    public void AnItemMovedToWhereItIsChangesNothing()
    {
        StoredItem[] owned = [Owned(41, InventoryKind.Equipment, 4, 510_001)];

        var placement = InventoryRules.Move(owned, Seen(owned[0]), owned[0].Place, 510_001)!;

        Assert.Equal((0, 0, 0, 0), (placement.Added.Count, placement.Moved.Count, placement.Merged.Count, placement.Changed.Count));
    }

    [Fact]
    public void AMoveOfItemsNotAsTheClientSeesThemIsRefused()
    {
        StoredItem[] owned = [Owned(41, InventoryKind.Items, 0, 500_001), Owned(42, InventoryKind.Items, 1, 500_002)];
        var seen = Seen(owned[0]);
        var free = new ItemPlace(InventoryKind.Items, 2);

        (SeenItem Item, ItemPlace Destination, uint DestinationItemId)[] refused =
        [
            (seen with { ItemUid = 43 }, free, 0),
            (seen with { Place = new(InventoryKind.Items, 3) }, free, 0),
            (seen with { Place = new(InventoryKind.Equipment, 0) }, free, 0),
            (seen with { ItemId = 500_002 }, free, 0),
            (seen, owned[1].Place, 0),
            (seen, owned[1].Place, 500_001),
            (seen, free, 500_002),
        ];

        Assert.All(refused, move => Assert.Null(InventoryRules.Move(owned, move.Item, move.Destination, move.DestinationItemId)));
    }

    [Theory]
    [InlineData(InventoryKind.Items, 80)]
    [InlineData(InventoryKind.Equipment, 16)]
    [InlineData((InventoryKind)4, 0)]
    public void AMoveToOrFromAPlaceNoInventoryHasIsAMistake(InventoryKind kind, byte position)
    {
        StoredItem[] owned = [Owned(41, InventoryKind.Items, 0, 500_001)];
        var nowhere = new ItemPlace(kind, position);

        Assert.Throws<ArgumentOutOfRangeException>(() => InventoryRules.Move(owned, Seen(owned[0]), nowhere, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => InventoryRules.Move(owned, Seen(owned[0]) with { Place = nowhere }, owned[0].Place, 500_001));
        Assert.Throws<ArgumentOutOfRangeException>(() => InventoryRules.Drop(owned, Seen(owned[0]) with { Place = nowhere }));
    }

    [Fact]
    public void AStackIsDroppedOnlyAsTheClientSeesIt()
    {
        StoredItem[] owned = [Owned(41, InventoryKind.Items, 0, 500_001, quantity: 12), Owned(42, InventoryKind.Equipment, 3, 510_001)];
        var seen = Seen(owned[0]);

        Assert.Equal(owned[0], InventoryRules.Drop(owned, seen));
        Assert.Equal(owned[1], InventoryRules.Drop(owned, Seen(owned[1])));
        Assert.All(
            [seen with { ItemUid = 42 }, seen with { Place = new(InventoryKind.Items, 1) }, seen with { ItemId = 500_002 }],
            item => Assert.Null(InventoryRules.Drop(owned, item)));
    }

    [Fact]
    public void UsingAnItemTakesOneOfItsStackAndAStackOfOneGoes()
    {
        StoredItem[] owned = [Owned(41, InventoryKind.Items, 0, 590_001, quantity: 3), Owned(42, InventoryKind.Items, 7, 590_001)];

        var fromStack = InventoryRules.Use(owned, Used(owned[0]))!.Value;
        var last = InventoryRules.Use(owned, Used(owned[1]))!.Value;

        Assert.Equal((owned[0], (ushort)2), (fromStack.Item, fromStack.Left));
        Assert.Equal((owned[1], (ushort)0), (last.Item, last.Left));
    }

    [Fact]
    public void AnItemIsUsedOnlyAsTheClientNamesItWhereverOnItsPageItIs()
    {
        StoredItem[] owned = [Owned(41, InventoryKind.Items, 9, 590_001), Owned(42, InventoryKind.Equipment, 3, 510_001)];
        var used = Used(owned[0]);

        Assert.Equal(owned[1], InventoryRules.Use(owned, Used(owned[1]))?.Item);
        Assert.All(
            [used with { ItemUid = 42 }, used with { Kind = InventoryKind.Equipment }, used with { ItemId = 590_002 }, used with { ItemUid = 43 }],
            item => Assert.Null(InventoryRules.Use(owned, item)));
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(3_000, 500, 3_500)]
    [InlineData(9_400, 600, 10_000)]
    [InlineData(9_401, 600, null)]
    [InlineData(10_000, 1, null)]
    [InlineData(12_000, 0, null)]
    [InlineData(uint.MaxValue, 1, null)]
    public void SoulPointsFromAnItemAddUpToTheClientsLimit(uint balance, uint points, int? sum)
    {
        Assert.Equal((uint?)sum, InventoryRules.WithSoulPoints(balance, points));
    }

    private static StoredItem[] FullItemsPage() =>
        [.. Enumerable.Range(0, InventoryCapacity.Of(InventoryKind.Items))
            .Select(position => Owned((ulong)(100 + position), InventoryKind.Items, (byte)position, (uint)(500_100 + position)))];

    private static ItemGrant Grant(uint itemId, ushort quantity = 1, ushort? days = null, byte? wornAs = null) =>
        new(itemId, quantity, days, wornAs, (ushort)(itemId % 9), 2, 3);

    private static ItemGrant Bingo(uint itemId, ushort quantity = 1) => new(itemId, quantity, null, null, 0, 0, 0, InventoryKind.Bingo);

    // What a grant of the same item gives, with no expiry.
    private static ItemDetails Details(uint itemId, ushort quantity = 1) => new(itemId, quantity, null, (ushort)(itemId % 9), 2, 3);

    private static StoredItem Owned(ulong uid, InventoryKind kind, byte position, uint itemId, ushort quantity = 1) =>
        new(uid, new ItemPlace(kind, position), Details(itemId, quantity));

    private static SeenItem Seen(StoredItem item) => new(item.ItemUid, item.Place, item.Details.ItemId);

    private static UsedItem Used(StoredItem item) => new(item.ItemUid, item.Place.Kind, item.Details.ItemId);
}
