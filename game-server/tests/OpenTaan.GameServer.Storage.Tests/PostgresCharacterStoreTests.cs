using Npgsql;
using OpenTaan.GameServer.Bingo;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Guilds;
using OpenTaan.GameServer.Inventories;
using OpenTaan.GameServer.Matches;
using OpenTaan.GameServer.Quests;
using OpenTaan.GameServer.Shop;
using OpenTaan.GameServer.Storage;
using OpenTaan.Protocol.Accounts;
using OpenTaan.Protocol.Bingo;
using OpenTaan.Protocol.Characters;
using OpenTaan.Tests.GameServer;

namespace OpenTaan.Tests.Storage;

/// <summary>The character contract, against characters kept in PostgreSQL, and what only the database can show.</summary>
[Collection(nameof(PostgresServer))]
public sealed class PostgresCharacterStoreTests(PostgresServer server) : CharacterStoreContract, IAsyncDisposable
{
    private TestDatabase? _database;

    [Fact]
    public async Task ACharacterBuiltOtherwiseThanItIsKeptIsRefusedAndNothingIsKept()
    {
        var store = await NewStoreAsync();
        await GivenAccountsAsync(1001);

        // Each of these is a value the store works out rather than keeps.
        Func<uint, Character>[] builtOtherwise =
        [
            Kimi(character => character with { Info = character.Info with { Gender = Gender.Female } }),
            Kimi(character => character with
            {
                Info = character.Info with { Gender = Gender.Female },
                Appearance = character.Appearance with { Gender = Gender.Female },
            }),
            Kimi(character => character with { Info = character.Info with { ExperienceCeiling = ExperienceCeiling + 1 } }),
            Kimi(character => character with { Info = character.Info with { GuildName = "Rồng Vàng" } }),
            Kimi(character => character with { Appearance = character.Appearance with { Field08 = character.CharacterId + 1 } }),
            Kimi(character => character with { HasFinishedTutorial = true }),
        ];

        foreach (var build in builtOtherwise)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(async () => await store.CreateAsync(1001, "Kimi", build, Cancel));
        }

        Assert.Empty(await store.FindByAccountAsync(1001, Cancel));
        Assert.False(await store.IsNameTakenAsync("Kimi", Cancel));
    }

    [Fact]
    public async Task ACharacterAtALevelPastTheTableOfLevelsIsRefusedSayingWhichCharacter()
    {
        var store = await NewStoreAsync();
        await GivenAccountsAsync(1001);
        var created = (await store.CreateAsync(1001, "Kimi", Builder(1001, "Kimi"), Cancel)).Character!;
        await _database!.ExecuteAsync($"UPDATE characters SET level = 110 WHERE character_id = {created.CharacterId}", Cancel);

        var problem = await Assert.ThrowsAsync<InvalidDataException>(async () => await store.FindByAccountAsync(1001, Cancel));

        Assert.Contains($"Character {created.CharacterId} is at level 110, past the table of levels", problem.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACharacterTakesItsAccountsGender()
    {
        var store = await NewStoreAsync();
        await _database!.ExecuteAsync(
            "INSERT INTO accounts (account_id, player_id, email, hashed_password, gender) VALUES (1001, 1, 'her@example.test', 'x', 2)",
            Cancel);

        var created = await store.CreateAsync(
            1001,
            "Kimi",
            Kimi(character => character with
            {
                Info = character.Info with { Gender = Gender.Female },
                Appearance = character.Appearance with { Gender = Gender.Female },
            }),
            Cancel);

        Assert.Equal(Gender.Female, Assert.Single(await (await ReopenAsync(store)).FindByAccountAsync(1001, Cancel)).Info.Gender);
        Assert.Equal(CharacterCreationOutcome.Created, created.Outcome);
    }

    [Fact]
    public async Task OnlyThePartsACharacterWearsAreRowsAndTheyGoWithIt()
    {
        var store = await NewStoreAsync();
        await GivenAccountsAsync(1001);
        var parts = new AppearanceSlot[AppearanceSlot.Count];
        parts[1] = new AppearanceSlot(110_001, 0, 0, 0);
        parts[5] = new AppearanceSlot(150_003, 2, 0, 0);
        var created = (await store.CreateAsync(1001, "Kimi", id => NewCharacter(id, 1001, "Kimi", parts), Cancel)).Character!;

        Assert.Equal(2L, await CountAsync("SELECT count(*) FROM character_parts"));

        await store.DeleteAsync(1001, created.CharacterId, Cancel);
        Assert.Equal(0L, await CountAsync("SELECT count(*) FROM character_parts"));
    }

    [Fact]
    public async Task TheDatabaseRefusesASecondCharacterForAnAccountWhoeverWritesIt()
    {
        var store = await NewStoreAsync();
        await GivenAccountsAsync(1001);
        await store.CreateAsync(1001, "Kimi", Builder(1001, "Kimi"), Cancel);

        var refusal = await Assert.ThrowsAsync<PostgresException>(() => _database!.ExecuteAsync(
            "INSERT INTO characters (account_id, slot_index, name, name_key) VALUES (1001, 1, 'Rồng', 'RỒNG')", Cancel));

        Assert.Equal("characters_one_per_account", refusal.ConstraintName);
    }

    [Theory]
    [InlineData("1, 16, 510001, 1, NULL", "position_fits_the_inventory")]
    [InlineData("2, 80, 500001, 1, NULL", "position_fits_the_inventory")]
    [InlineData("3, 256, 906, 1, NULL", "position_fits_the_inventory")]
    [InlineData("4, 0, 500001, 1, NULL", "item_kind_is_kept")]
    [InlineData("3, 0, 906, 1, '2030-01-01 00:00:00+00'", "bingo_items_never_expire")]
    [InlineData("2, 2, 0, 1, NULL", "item_fits_the_client")]
    [InlineData("2, 2, 4294967296, 1, NULL", "item_fits_the_client")]
    [InlineData("2, 2, 500001, 0, NULL", "item_fits_the_client")]
    [InlineData("2, 2, 500001, 65536, NULL", "item_fits_the_client")]
    [InlineData("2, 2, 500001, 1, '2079-06-01 00:00:00+00'", "expiry_fits_the_client")]
    [InlineData("2, 1, 500001, 1, NULL", "one_item_per_position")]
    public async Task TheDatabaseRefusesAnItemTheClientCouldNotBeShownWhoeverWritesIt(string values, string constraint)
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);
        await ((IInventoryStore)store).GrantAsync(kimi, [new(500_001, 1, null, null, 0, 0, 0), new(500_002, 1, null, null, 0, 0, 0)],
            DateTimeOffset.UnixEpoch, Cancel);

        var refusal = await Assert.ThrowsAsync<PostgresException>(() => _database!.ExecuteAsync(
            "INSERT INTO character_items (character_id, kind, position, item_id, quantity, expires_at, variant1, variant2, variant3) " +
            $"VALUES ({kimi}, {values}, 0, 0, 0)",
            Cancel));

        Assert.Equal(constraint, refusal.ConstraintName);
    }

    [Theory]
    [InlineData("'{7}'", "NULL")]
    [InlineData("NULL", "'{1}'")]
    [InlineData("'{7}'", "'{1,2}'")]
    [InlineData("'{-1}'", "'{1}'")]
    [InlineData("'{256}'", "'{1}'")]
    [InlineData("'{NULL}'", "'{1}'")]
    [InlineData("'{7}'", "'{NULL}'")]
    [InlineData("'{7}'", "'{NaN}'")]
    [InlineData("'{7}'", "'{Infinity}'")]
    [InlineData("'{7}'", "'{-Infinity}'")]
    public async Task TheDatabaseRefusesAbilitiesTheClientCouldNotBeSent(string types, string values)
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);
        await ((IInventoryStore)store).GrantAsync(kimi, [new(525_001, 1, null, null, 0, 0, 0)], DateTimeOffset.UnixEpoch, Cancel);

        var refused = await Assert.ThrowsAsync<PostgresException>(() =>
            _database!.ExecuteAsync($"UPDATE character_items SET option_types = {types}, option_values = {values} WHERE character_id = {kimi}", Cancel));

        Assert.Equal("options_fit_the_client", refused.ConstraintName);
    }

    [Fact]
    public async Task TwoItemsSwapPositionsInOneStatement()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);
        var items = (IInventoryStore)store;
        await items.GrantAsync(kimi, [new(500_001, 1, null, null, 0, 0, 0), new(500_002, 1, null, null, 0, 0, 0)],
            DateTimeOffset.UnixEpoch, Cancel);

        await _database!.ExecuteAsync($"UPDATE character_items SET position = 1 - position WHERE character_id = {kimi}", Cancel);

        Assert.Equal([500_002u, 500_001u], (await items.ReadItemsAsync(kimi, Cancel)).Select(item => item.Details.ItemId));
    }

    [Fact]
    public async Task AMoveWaitsForAChangeUnderWayToItsCharactersItemsAndJudgesTheItemsThatChangeLeaves()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);
        var items = (IInventoryStore)store;
        var owned = (await items.GrantAsync(kimi, [new(500_001, 1, null, null, 0, 0, 0), new(500_002, 1, null, null, 0, 0, 0)],
            DateTimeOffset.UnixEpoch, Cancel)).Items;
        var free = new ItemPlace(InventoryKind.Items, 79);

        var move = await WhileAChangeIsUnderWayAsync(kimi, owned[1], free,
            () => items.MoveAsync(kimi, Seen(owned[0]), free, 0, Cancel).AsTask());

        Assert.Equal(ChangeOutcome.NotAsSeen, move.Outcome);
        Assert.Equal([owned[0], owned[1] with { Place = free }], await items.ReadItemsAsync(kimi, Cancel));
    }

    [Fact]
    public async Task ADropWaitsForAChangeUnderWayToItsCharactersItemsAndJudgesTheItemsThatChangeLeaves()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);
        var items = (IInventoryStore)store;
        var owned = Assert.Single((await items.GrantAsync(kimi, [new(500_001, 1, null, null, 0, 0, 0)], DateTimeOffset.UnixEpoch, Cancel)).Items);
        var moved = new ItemPlace(InventoryKind.Items, 79);

        var drop = await WhileAChangeIsUnderWayAsync(kimi, owned, moved, () => items.DropAsync(kimi, Seen(owned), Cancel).AsTask());

        Assert.Equal(ChangeOutcome.NotAsSeen, drop.Outcome);
        Assert.Equal([owned with { Place = moved }], await items.ReadItemsAsync(kimi, Cancel));
    }

    [Fact]
    public async Task ARenameWaitsForAChangeUnderWayToItsCharactersItemsAndJudgesTheItemsThatChangeLeaves()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);
        var items = (IInventoryStore)store;
        var card = Assert.Single((await items.GrantAsync(kimi, [new(590_001, 1, null, null, 0, 0, 0)], DateTimeOffset.UnixEpoch, Cancel)).Items);

        var rename = await WhileUnderWayAsync(
            [$"SELECT 1 FROM characters WHERE character_id = {kimi} FOR UPDATE", $"DELETE FROM character_items WHERE item_uid = {card.ItemUid}"],
            () => items.RenameAsync(kimi, new(card.ItemUid, card.Place.Kind, card.Details.ItemId), "Phương", DateTimeOffset.UnixEpoch, Cancel).AsTask());

        Assert.Equal(RenameOutcome.NotAsSeen, rename.Outcome);
        Assert.Equal("Kimi", (await store.FindByIdAsync(kimi, Cancel))!.Name);
    }

    [Fact]
    public async Task SoulPointsFromAnItemWaitForAChangeUnderWayAndAddToWhatItLeaves()
    {
        var store = await NewStoreAsync();
        var (kimi, rong) = await TwoCharactersAsync(store);
        var items = (IInventoryStore)store;
        var card = Assert.Single((await items.GrantAsync(kimi, [new(591_001, 2, null, null, 0, 0, 0)], DateTimeOffset.UnixEpoch, Cancel)).Items);
        var gone = Assert.Single((await items.GrantAsync(rong, [new(591_001, 1, null, null, 0, 0, 0)], DateTimeOffset.UnixEpoch, Cancel)).Items);

        // As a match pays a pair of soul mates, and as the item is used at another connection.
        var added = await WhileUnderWayAsync(
            [$"UPDATE characters SET soul_points = 9000 WHERE character_id = {kimi}"],
            () => items.AddSoulPointsAsync(kimi, new(card.ItemUid, card.Place.Kind, card.Details.ItemId), 600, DateTimeOffset.UnixEpoch, Cancel).AsTask());
        var full = await items.AddSoulPointsAsync(kimi, new(card.ItemUid, card.Place.Kind, card.Details.ItemId), 600, DateTimeOffset.UnixEpoch, Cancel);
        var late = await WhileUnderWayAsync(
            [$"SELECT 1 FROM characters WHERE character_id = {rong} FOR UPDATE", $"DELETE FROM character_items WHERE item_uid = {gone.ItemUid}"],
            () => items.AddSoulPointsAsync(rong, new(gone.ItemUid, gone.Place.Kind, gone.Details.ItemId), 600, DateTimeOffset.UnixEpoch, Cancel).AsTask());

        Assert.Equal((SoulPointsOutcome.Added, SoulPointsOutcome.Full, SoulPointsOutcome.NotAsSeen), (added.Outcome, full.Outcome, late.Outcome));
        Assert.Equal((9_600u, 0u), ((await store.FindByIdAsync(kimi, Cancel))!.Info.SoulPoints, (await store.FindByIdAsync(rong, Cancel))!.Info.SoulPoints));
    }

    [Fact]
    public async Task ARenameToANameAnotherCharacterIsTakingWaitsForItAndIsRefusedOnceItIsTaken()
    {
        var store = await NewStoreAsync();
        var (kimi, rong) = await TwoCharactersAsync(store);
        var items = (IInventoryStore)store;
        var card = Assert.Single((await items.GrantAsync(kimi, [new(590_001, 1, null, null, 0, 0, 0)], DateTimeOffset.UnixEpoch, Cancel)).Items);

        // Taken after the rename has found the name free, and before it writes it.
        var rename = await WhileUnderWayAsync(
            [$"UPDATE characters SET name = 'Phương', name_key = '{CharacterNames.KeyOf("Phương")}' WHERE character_id = {rong}"],
            () => items.RenameAsync(kimi, new(card.ItemUid, card.Place.Kind, card.Details.ItemId), "Phương", DateTimeOffset.UnixEpoch, Cancel).AsTask());

        Assert.Equal(RenameOutcome.NameTaken, rename.Outcome);
        Assert.Equal(("Kimi", "Phương"), ((await store.FindByIdAsync(kimi, Cancel))!.Name, (await store.FindByIdAsync(rong, Cancel))!.Name));
        Assert.Equal([card], await items.ReadItemsAsync(kimi, Cancel));
    }

    [Fact]
    public async Task APurchaseIsRecordedWithWhatItCostAndGaveAndStaysOnRecordOnceItsCharacterIsDeleted()
    {
        var store = await NewStoreAsync();
        await GivenAccountsAsync(1001);
        var kimi = (await store.CreateAsync(1001, "Kimi", id => NewCharacter(id, 1001, "Kimi"), Cancel)).Character!.CharacterId;
        var row = new ShopRow(7005, ShopCurrency.Cash, 1_250, [new ShopRowItem(520_004, 1, Days: 7), new ShopRowItem(530_002, 2)], GivenGold: 37_500);
        ItemGrant[] grants = [new(520_004, 1, 7, null, 0, 0, 0), new(530_002, 2, null, null, 0, 0, 0)];

        var bought = await ((IShopStore)store).BuyAsync(kimi, row, grants, null, new DateTimeOffset(2026, 12, 22, 10, 15, 30, TimeSpan.FromHours(7)), Cancel);
        Assert.True(await store.DeleteAsync(1001, kimi, Cancel));

        Assert.Equal(PurchaseOutcome.Bought, bought.Outcome);
        Assert.Equal(
            $"1001 {kimi} 7005 cash 1250 {StartingCash - 1_250} 37500 2026-12-22 03:15:30",
            await TextAsync("SELECT concat_ws(' ', account_id, character_id, shop_item_id, currency, price, balance_after, given_gold, " +
                "to_char(bought_at AT TIME ZONE 'UTC', 'YYYY-MM-DD HH24:MI:SS')) FROM character_purchases"));
        Assert.Equal(
            "0 520004 1 7, 1 530002 2 never",
            await TextAsync("SELECT string_agg(concat_ws(' ', line, item_id, quantity, coalesce(days::text, 'never')), ', ' ORDER BY line) " +
                "FROM character_purchase_items"));
    }

    [Fact]
    public async Task APurchaseIsRecordedWithTheBingoCardItSoldAndTheCardGoesWithItsCharacter()
    {
        var store = await NewStoreAsync();
        await GivenAccountsAsync(1001);
        var kimi = (await store.CreateAsync(1001, "Kimi", id => NewCharacter(id, 1001, "Kimi"), Cancel)).Character!.CharacterId;
        var row = new ShopRow(7010, ShopCurrency.Cash, 100, [], BingoCardId: 81);
        await ((IShopStore)store).BuyAsync(
            kimi, row, [], new BingoRewardDefinition(BingoRewardKind.Gold, 9_000, 1, 0, 0, 0, 0), DateTimeOffset.UnixEpoch, Cancel);
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM character_bingo_cards"));

        Assert.True(await store.DeleteAsync(1001, kimi, Cancel));

        Assert.Equal(0, await CountAsync("SELECT count(*) FROM character_bingo_cards"));
        Assert.Equal("7010 81", await TextAsync("SELECT concat_ws(' ', shop_item_id, bingo_card_def_id) FROM character_purchases"));
    }

    [Fact]
    public async Task AClaimIsRecordedAndStaysOnceItsCharacterIsGone()
    {
        var store = await NewStoreAsync();
        await GivenAccountsAsync(1001);
        var kimi = (await store.CreateAsync(1001, "Kimi", id => NewCharacter(id, 1001, "Kimi"), Cancel)).Character!.CharacterId;
        var card = (await ((IShopStore)store).BuyAsync(
            kimi, new ShopRow(7010, ShopCurrency.Cash, 100, [], BingoCardId: 81), [],
            new BingoRewardDefinition(BingoRewardKind.Gold, 9_000, 1, 0, 0, 0, 0), DateTimeOffset.UnixEpoch, Cancel)).Card!;
        await _database!.ExecuteAsync(
            $"INSERT INTO character_bingo_cells (card_id, position, filled_at) SELECT {card.CardId}, position, now() FROM generate_series(0, 2) AS position", Cancel);
        var definition = new BingoCardDefinition(81, 3, 1,
            [.. Enumerable.Range(0, 9).Select(position => new BingoCellDefinition((byte)position, BingoCellKind.Material, 1, 500_001, 1))], [card.Reward]);

        var claim = await ((IBingoStore)store).ClaimAsync(kimi, card.CardId, definition, [], DateTimeOffset.UnixEpoch, Cancel);

        Assert.Equal(BingoClaimOutcome.Claimed, claim.Outcome);
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM character_bingo_cells"));
        Assert.True(await store.DeleteAsync(1001, kimi, Cancel));
        Assert.Equal($"1001 {kimi} {card.CardId} 81 2 9000 0 0", await TextAsync(
            "SELECT concat_ws(' ', account_id, character_id, card_id, card_def_id, reward_kind, reward_item_or_amount, reward_quantity, " +
            "extract(epoch FROM claimed_at)::int) FROM character_bingo_claims"));
    }

    [Fact]
    public async Task WhatWasDoneOfAQuestIsReadBackAndGoesWhenItIsDroppedOrGivenAnew()
    {
        var store = await NewStoreAsync();
        var (kimi, rong) = await TwoCharactersAsync(store);
        var given = new DateTimeOffset(2026, 3, 10, 12, 0, 0, TimeSpan.Zero);
        await GiveAsync(store, kimi, given);
        await GiveAsync(store, rong, given);
        await _database!.ExecuteAsync(
            "INSERT INTO character_quest_goals (character_id, quest_id, goal, count) " +
            $"VALUES ({kimi}, {OnceQuest}, 1, 65535), ({kimi}, {OnceQuest}, 0, 4), ({kimi}, {DailyQuest}, 0, 1), ({rong}, {OnceQuest}, 0, 7)", Cancel);

        var counted = await GiveAsync(store, kimi, given);
        Assert.Equal(new Dictionary<byte, ushort> { [0] = 4, [1] = 65535 }, counted!.Quests[0].Counts);

        Assert.True(await DropAsync(store, kimi, OnceQuest, given));
        Assert.Empty((await GiveAsync(store, kimi, given))!.Quests[0].Counts);

        // A daily quest whose reward was claimed starts again from nothing, and no other quest does.
        await _database.ExecuteAsync($"UPDATE character_quests SET state = 'claimed', ended_at = taken_at WHERE character_id = {kimi} AND quest_id = {DailyQuest}", Cancel);
        var claimed = (await GiveAsync(store, kimi, given))!.Quests[1];
        Assert.Equal((QuestState.Claimed, (DateTimeOffset?)given), (claimed.State, claimed.EndedAt));
        var again = await GiveAsync(store, kimi, given.AddDays(1));
        Assert.Equal([StoredQuest.Given(OnceQuest, given.AddDays(1)), StoredQuest.Given(DailyQuest, given.AddDays(1))], again!.Quests);
        Assert.Equal(new Dictionary<byte, ushort> { [0] = 7 }, (await GiveAsync(store, rong, given.AddDays(1)))!.Quests[0].Counts);
    }

    [Fact]
    public async Task AQuestsRewardIsRecordedWithWhatItGaveAndStaysOnRecordOnceItsCharacterIsDeleted()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);
        var given = new DateTimeOffset(2026, 3, 10, 19, 0, 0, TimeSpan.FromHours(7));
        await OfferAsync(store, kimi, given);
        var expiry = new DateTimeOffset(2030, 1, 15, 23, 59, 0, TimeSpan.FromHours(7));

        var claim = await ClaimAsync(store, kimi, PaidQuest, given.AddHours(1), doubled: true,
            grants: [new(530_001, 6, null, null, 0, 0, 0), new(520_004, 1, null, null, 0, 0, 0, ExpiresAt: expiry)]);
        Assert.Equal(QuestClaimOutcome.Claimed, claim.Outcome);
        Assert.Equal(QuestClaimOutcome.NoSuchQuest, (await ClaimAsync(store, kimi, PaidQuest)).Outcome);
        Assert.True(await store.DeleteAsync(1001, kimi, Cancel));

        Assert.Equal($"1001 {kimi} {PaidQuest} t 300 80 2026-03-10 12:00 2026-03-10 13:00", await TextAsync(
            "SELECT string_agg(concat_ws(' ', account_id, character_id, quest_id, doubled, experience, gold, " +
            "to_char(taken_at AT TIME ZONE 'UTC', 'YYYY-MM-DD HH24:MI'), to_char(claimed_at AT TIME ZONE 'UTC', 'YYYY-MM-DD HH24:MI')), ', ') FROM character_quest_claims"));
        Assert.Equal("0 530001 6 never, 1 520004 1 2030-01-15 16:59", await TextAsync(
            "SELECT string_agg(concat_ws(' ', line, item_id, quantity, coalesce(to_char(expires_at AT TIME ZONE 'UTC', 'YYYY-MM-DD HH24:MI'), 'never')), ', ' ORDER BY line) " +
            "FROM character_quest_claim_items"));
    }

    [Fact]
    public async Task AnItemsExpiryIsRecordedAsTheItemKeepsIt()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);
        await OfferAsync(store, kimi);
        var now = new DateTimeOffset(2026, 3, 10, 13, 0, 0, 750, TimeSpan.Zero);

        var claim = await ClaimAsync(store, kimi, PaidQuest, now, grants:
            [new(520_001, 1, Days: 2, null, 0, 0, 0), new(520_004, 1, null, null, 0, 0, 0, ExpiresAt: now.AddDays(3))]);

        Assert.Equal([now.AddMilliseconds(-750).AddDays(2), now.AddMilliseconds(-750).AddDays(3)], claim.Items.Select(item => item.Details.ExpiresAt));
        Assert.Equal(2, await CountAsync(
            "SELECT count(*) FROM character_quest_claim_items AS given JOIN character_items AS item USING (item_id, expires_at)"));
    }

    [Fact]
    public async Task AQuestWhoseClaimCannotBeRecordedPaysNothing()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);
        var quests = (await OfferAsync(store, kimi)).Quests;
        var before = (await store.FindByIdAsync(kimi, Cancel))!.Info;
        await _database!.ExecuteAsync(
            "INSERT INTO character_quest_claims (account_id, character_id, quest_id, taken_at, doubled, experience, gold, claimed_at) " +
            $"SELECT 1001, character_id, quest_id, taken_at, false, 0, 0, now() FROM character_quests WHERE quest_id = {PaidQuest}", Cancel);

        await Assert.ThrowsAsync<PostgresException>(() => ClaimAsync(store, kimi, PaidQuest, grants: [new(520_001, 1, null, null, 0, 0, 0)]));

        Assert.Equal(before, (await store.FindByIdAsync(kimi, Cancel))!.Info);
        Assert.Empty(await ((IInventoryStore)store).ReadItemsAsync(kimi, Cancel));
        Assert.Equal(quests, (await OfferAsync(store, kimi)).Quests);
    }

    [Fact]
    public async Task AQuestIsDoneByWhatIsKeptOfItsGoals()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);
        await OfferAsync(store, kimi);
        await ClaimAsync(store, kimi, PaidQuest);
        const uint AfterPaid = 64;
        await _database!.ExecuteAsync($"INSERT INTO character_quest_goals (character_id, quest_id, goal, count) VALUES ({kimi}, {AfterPaid}, 0, 3)", Cancel);
        Assert.Equal(QuestClaimOutcome.NotDone, (await ClaimAsync(store, kimi, AfterPaid)).Outcome);

        await _database.ExecuteAsync($"UPDATE character_quest_goals SET count = 4 WHERE character_id = {kimi}", Cancel);

        Assert.Equal(QuestClaimOutcome.Claimed, (await ClaimAsync(store, kimi, AfterPaid)).Outcome);
    }

    [Fact]
    public async Task TheDatabaseRefusesASecondClaimOfAQuestGivenOnceWhoeverWritesIt()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);
        await OfferAsync(store, kimi);
        await ClaimAsync(store, kimi, PaidQuest);

        var refusal = await Assert.ThrowsAsync<PostgresException>(() => _database!.ExecuteAsync(
            "INSERT INTO character_quest_claims (account_id, character_id, quest_id, taken_at, doubled, experience, gold, claimed_at) " +
            "SELECT account_id, character_id, quest_id, taken_at, doubled, experience, gold, now() FROM character_quest_claims", Cancel));

        Assert.Equal("one_claim_each_time_it_is_given", refusal.ConstraintName);
    }

    [Theory]
    [InlineData("0, 'active', NULL", "quest_fits_the_client")]
    [InlineData("4294967296, 'active', NULL", "quest_fits_the_client")]
    [InlineData("5, 'done', now()", "quest_state_is_known")]
    [InlineData("5, 'active', now()", "only_an_active_quest_has_not_ended")]
    [InlineData("5, 'claimed', NULL", "only_an_active_quest_has_not_ended")]
    [InlineData("5, 'dropped', NULL", "only_an_active_quest_has_not_ended")]
    public async Task TheDatabaseRefusesAQuestThatCouldNotStandSoWhoeverWritesIt(string values, string constraint)
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);

        var refusal = await Assert.ThrowsAsync<PostgresException>(() => _database!.ExecuteAsync(
            $"INSERT INTO character_quests (character_id, taken_at, quest_id, state, ended_at) VALUES ({kimi}, now(), {values})", Cancel));

        Assert.Equal(constraint, refusal.ConstraintName);
    }

    [Theory]
    [InlineData("-1, 1", "goal_is_in_the_list")]
    [InlineData("8, 1", "goal_is_in_the_list")]
    [InlineData("0, 0", "count_fits_the_client")]
    [InlineData("0, 65536", "count_fits_the_client")]
    public async Task TheDatabaseRefusesACountTheClientCouldNotBeShownWhoeverWritesIt(string values, string constraint)
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);
        await GiveAsync(store, kimi, DateTimeOffset.UnixEpoch);

        var refusal = await Assert.ThrowsAsync<PostgresException>(() => _database!.ExecuteAsync(
            $"INSERT INTO character_quest_goals (character_id, quest_id, goal, count) VALUES ({kimi}, {OnceQuest}, {values})", Cancel));

        Assert.Equal(constraint, refusal.ConstraintName);
    }

    [Theory]
    [InlineData("0, 1, 1, 1, 1, 0, NULL, NULL", "card_fits_the_client")]
    [InlineData("81, 4, 1, 1, 1, 0, NULL, NULL", "reward_kind_is_known")]
    [InlineData("81, 1, 0, 1, 1, 0, NULL, NULL", "reward_fits_the_client")]
    [InlineData("81, 1, 1, 0, 1, 0, NULL, NULL", "reward_fits_the_client")]
    [InlineData("81, 1, 1, 1, 4294967296, 0, NULL, NULL", "reward_fits_the_client")]
    [InlineData("81, 1, 1, 1, 1, 4294967296, NULL, NULL", "reward_fits_the_client")]
    [InlineData("81, 1, 1, 1, 1, 0, 0, NULL", "reward_fits_the_client")]
    [InlineData("81, 1, 1, 1, 1, 0, NULL, '2079-06-06 00:00:00'", "reward_fits_the_client")]
    public async Task TheDatabaseRefusesABingoCardTheClientCouldNotBeShownWhoeverWritesIt(string values, string constraint)
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);

        var refusal = await Assert.ThrowsAsync<PostgresException>(() => _database!.ExecuteAsync(
            "INSERT INTO character_bingo_cards (character_id, bought_at, reward_variant2, reward_variant3, card_def_id, reward_kind, " +
            "reward_item_or_amount, reward_weight, reward_quantity, reward_variant1, reward_days, reward_expires) " +
            $"VALUES ({kimi}, now(), 0, 0, {values})",
            Cancel));

        Assert.Equal(constraint, refusal.ConstraintName);
    }

    [Fact]
    public async Task ARefusedPurchaseIsNotRecorded()
    {
        var store = await NewStoreAsync();
        await GivenAccountsAsync(1001);
        var kimi = (await store.CreateAsync(1001, "Kimi", id => NewCharacter(id, 1001, "Kimi"), Cancel)).Character!.CharacterId;
        var shop = (IShopStore)store;
        var dear = new ShopRow(7001, ShopCurrency.Gold, 1, [new ShopRowItem(520_001, 1)]);
        var free = new ShopRow(7002, ShopCurrency.Gold, 0, [new ShopRowItem(520_002, 1)]);
        await ((IInventoryStore)store).GrantAsync(kimi,
            [.. Enumerable.Range(0, InventoryCapacity.Of(InventoryKind.Items)).Select(index => new ItemGrant((uint)(500_100 + index), 1, null, null, 0, 0, 0))],
            DateTimeOffset.UnixEpoch, Cancel);

        var tooDear = await shop.BuyAsync(kimi, dear, [new(520_001, 1, null, null, 0, 0, 0)], null, DateTimeOffset.UnixEpoch, Cancel);
        var full = await shop.BuyAsync(kimi, free, [new(520_002, 1, null, null, 0, 0, 0)], null, DateTimeOffset.UnixEpoch, Cancel);

        Assert.Equal((PurchaseOutcome.NotEnoughMoney, PurchaseOutcome.InventoryFull), (tooDear.Outcome, full.Outcome));
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM character_purchases"));
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM character_purchase_items"));
    }

    protected override async Task<ICharacterStore> NewStoreAsync()
    {
        _database = await server.NewDatabaseAsync(Cancel);
        return Store();
    }

    // A store over new connections, as after the server restarts.
    protected override Task<ICharacterStore> ReopenAsync(ICharacterStore store) => Task.FromResult<ICharacterStore>(Store());

    protected override IGuildStore GuildsOf(ICharacterStore store) => new PostgresGuildStore(_database!.Open(), GuildSettings);

    protected override async Task GivenAccountsAsync(params uint[] accountIds)
    {
        foreach (var accountId in accountIds)
        {
            await _database!.ExecuteAsync(
                "INSERT INTO accounts (account_id, player_id, email, hashed_password, gender, cash) " +
                $"VALUES ({accountId}, {accountId}, 'player{accountId}@example.test', 'x', 1, {StartingCash})",
                Cancel);
        }
    }

    protected override async Task<uint> CashOfAsync(uint accountId) =>
        checked((uint)await CountAsync($"SELECT cash FROM accounts WHERE account_id = {accountId}"));

    public async ValueTask DisposeAsync()
    {
        if (_database is not null)
        {
            await _database.DisposeAsync();
        }
    }

    [Fact]
    public async Task AMatchIsKeptWithWhatItPaidEachCharacterAndItsRecordOutlivesADeletedOne()
    {
        var store = await NewStoreAsync();
        var (kimi, rong) = await TwoCharactersAsync(store);
        var matchId = Guid.NewGuid();
        MatchPayment[] payments =
        [
            Paid(kimi, 0, won: true, 60, 180),
            new(rong, 2, MatchEnding.Left, Won: false, Experience: 0, Gold: 0),
        ];

        await store.KeepMatchAsync(MatchOf(matchId, payments) with { MissionDifficulty = 2, WinningTeam = 1 }, Cancel);
        Assert.True(await store.DeleteAsync(1002, rong, Cancel));

        Assert.Equal(
            $"{matchId}|7|11|3|2|1|2026-11-27 09:00:00+00|2026-11-27 09:12:00+00",
            await TextAsync(
                "SELECT concat_ws('|', match_id, room_number, channel_id, map_id, mission_difficulty, winning_team, " +
                "to_char(started_at AT TIME ZONE 'UTC', 'YYYY-MM-DD HH24:MI:SS+00'), to_char(ended_at AT TIME ZONE 'UTC', 'YYYY-MM-DD HH24:MI:SS+00')) FROM matches"));
        Assert.Equal(
            $"{kimi}|0|played|t|60|180;{rong}|2|left|f|0|0",
            await TextAsync(
                "SELECT string_agg(concat_ws('|', character_id, slot, ending, won, experience, gold), ';' ORDER BY character_id) " +
                $"FROM match_payments WHERE match_id = '{matchId}'"));
    }

    [Fact]
    public async Task GoldAndExperienceStopAtTheMostTheClientCanBeShown()
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);
        await _database!.ExecuteAsync(
            $"UPDATE characters SET level = 109, experience = 18063200, gold = 4294967200, wins = 4294967295 WHERE character_id = {kimi}",
            Cancel);

        var kept = await store.KeepMatchAsync(MatchOf(Guid.NewGuid(), Paid(kimi, 0, won: true, 60, 180)), Cancel);

        Assert.Equal(new CharacterProgress(109, 18063236, uint.MaxValue, uint.MaxValue, 0), kept[kimi]);
    }

    [Theory]
    [InlineData("gave_up", false, 1, 0, "paid_only_for_playing")]
    [InlineData("left", false, 0, 1, "paid_only_for_playing")]
    [InlineData("left", true, 0, 0, "leaving_loses")]
    public async Task TheDatabaseRefusesToPayAPlayerWhoGaveUpOrLeftOrToCountALeaversWin(
        string ending, bool won, int experience, int gold, string constraint)
    {
        var store = await NewStoreAsync();
        var (kimi, _) = await TwoCharactersAsync(store);
        var matchId = Guid.NewGuid();
        await store.KeepMatchAsync(MatchOf(matchId), Cancel);

        var refused = await Assert.ThrowsAsync<PostgresException>(() => _database!.ExecuteAsync(
            "INSERT INTO match_payments (match_id, character_id, slot, ending, won, experience, gold) " +
            $"VALUES ('{matchId}', {kimi}, 0, '{ending}', {won}, {experience}, {gold})",
            Cancel));

        Assert.Equal(constraint, refused.ConstraintName);
    }

    // Account 1001's character Kimi, built as creation builds it and then changed.
    private static Func<uint, Character> Kimi(Func<Character, Character> change) => id => change(NewCharacter(id, 1001, "Kimi"));

    private PostgresCharacterStore Store() =>
        new(_database!.Open(), ItemTable);

    private async Task<string?> TextAsync(string sql)
    {
        await using var command = _database!.Open().CreateCommand(sql);
        return (string?)await command.ExecuteScalarAsync(Cancel);
    }

    private async Task<long> CountAsync(string sql)
    {
        await using var command = _database!.Open().CreateCommand(sql);
        return (long)(await command.ExecuteScalarAsync(Cancel))!;
    }

    // What a change to a character's items gives when it starts while another, which
    // holds the character's row as every change does and has moved item to place, is under
    // way: the other is committed once the change waits for it.
    private Task<InventoryChange> WhileAChangeIsUnderWayAsync(
        uint characterId, StoredItem item, ItemPlace place, Func<Task<InventoryChange>> change) =>
        WhileUnderWayAsync(
            [
                $"SELECT 1 FROM characters WHERE character_id = {characterId} FOR UPDATE",
                $"UPDATE character_items SET kind = {(int)place.Kind}, position = {place.Position} WHERE item_uid = {item.ItemUid}",
            ],
            change);

    // What a change gives when it starts while a transaction that has run underWay is
    // still open: that transaction is committed once the change waits for a lock it holds.
    private async Task<T> WhileUnderWayAsync<T>(IReadOnlyList<string> underWaySql, Func<Task<T>> change)
    {
        await using var other = _database!.Open();
        await using var connection = await other.OpenConnectionAsync(Cancel);
        await using var underWay = await connection.BeginTransactionAsync(Cancel);
        foreach (var sql in underWaySql)
        {
            await using var command = new NpgsqlCommand(sql, connection, underWay);
            await command.ExecuteNonQueryAsync(Cancel);
        }

        var started = change();
        await WaitingForALockAsync(other);
        await underWay.CommitAsync(Cancel);
        return await started;
    }

    private static SeenItem Seen(StoredItem item) => new(item.ItemUid, item.Place, item.Details.ItemId);

    // Returns once a connection to the database waits for a lock another holds.
    private static async Task WaitingForALockAsync(NpgsqlDataSource database)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        patience.CancelAfter(TimeSpan.FromSeconds(30));
        while (true)
        {
            await using var command = database.CreateCommand(
                "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'");
            if ((long)(await command.ExecuteScalarAsync(patience.Token))! > 0)
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(10), patience.Token);
        }
    }
}
