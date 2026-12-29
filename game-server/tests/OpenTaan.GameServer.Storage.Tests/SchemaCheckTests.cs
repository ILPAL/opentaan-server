using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OpenTaan.GameServer.Accounts;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Guilds;
using OpenTaan.GameServer.Inventories;
using OpenTaan.GameServer.Shop;
using OpenTaan.GameServer.Matches;
using OpenTaan.GameServer.SoulMates;
using OpenTaan.GameServer.Storage;
using OpenTaan.Protocol;
using OpenTaan.Protocol.Accounts;
using OpenTaan.Protocol.Bingo;
using OpenTaan.Protocol.Characters;
using OpenTaan.Tests.GameServer;

namespace OpenTaan.Tests.Storage;

/// <summary>
/// The check that stops the server on a schema too old for it, read from Flyway's own
/// record of the migrations it ran. Each test edits that record in a database of its own.
/// </summary>
[Collection(nameof(PostgresServer))]
public sealed class SchemaCheckTests(PostgresServer server)
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ADatabaseWithEveryMigrationIsReadyForThisCode()
    {
        await using var database = await server.NewDatabaseAsync(Cancel);
        var source = database.Open();

        Assert.True(await SchemaCheck.AppliedVersionAsync(source, Cancel) >= SchemaCheck.RequiredVersion);
        await Check(source).StartAsync(Cancel);
    }

    [Fact]
    public async Task EveryStoreWorksOnADatabaseAtExactlyTheMigrationTheServerSaysItNeeds()
    {
        // A database upgraded no further than the check lets through must hold every table
        // and column the stores use, or the check would let the server start and then fail.
        await using var database = await server.DatabaseAtAsync(SchemaCheck.RequiredVersion, Cancel);
        var source = database.Open();
        Assert.Equal(SchemaCheck.RequiredVersion, await SchemaCheck.AppliedVersionAsync(source, Cancel));
        await Check(source).StartAsync(Cancel);

        var accounts = new PostgresAccountStore(source, Options.Create(new AccountOptions()));
        var password = await SessionHarness.FastPasswords.HashAsync(new Secret("5f4dcc3b5aa765d61d8327deb882cf99"), Cancel);
        var account = (await accounts.CreateAsync("player@example.test", password, Gender.Female, Cancel))!;
        Assert.NotNull(await accounts.ReplacePasswordAsync(account.AccountId, password, Cancel));

        var characters = new PostgresCharacterStore(source, ItemTable.None);
        var parts = new AppearanceSlot[AppearanceSlot.Count];
        parts[1] = new AppearanceSlot(110_001, 1, 2, 3);
        var created = await characters.CreateAsync(account.AccountId, "Rồng", id => new Character(
            account.AccountId,
            new CharacterInfo(id, "Rồng", 1, 0, 0, 300, 0, Gender.Female, 0, 0, 0, 0, 0, 0, 0, 0, 0, string.Empty),
            Character.AppearanceOf(Gender.Female, id, 1, parts)), Cancel);
        Assert.Equal(CharacterCreationOutcome.Created, created.Outcome);
        Assert.True(await characters.FinishTutorialAsync(created.Character!.CharacterId, Cancel));
        Assert.True(await characters.IsNameTakenAsync("rỒng", Cancel));
        Assert.Equal(created.Character with { HasFinishedTutorial = true }, Assert.Single(await characters.FindByAccountAsync(account.AccountId, Cancel)));
        var match = new MatchRecord(
            Guid.NewGuid(), 1, 11, 0, MissionDifficulty: null, WinningTeam: 1, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch,
            [new MatchPayment(created.Character.CharacterId, 0, MatchEnding.Played, Won: true, Experience: 40, Gold: 60)
                { Medals = new MedalAwards(1, 0, 0) }])
        {
            Cards = [new MatchCardOffer(created.Character.CharacterId, 0, CardRewardKind.Gold, 50)],
        };
        var kept = await characters.KeepMatchAsync(match, Cancel);
        Assert.Equal(new CharacterProgress(1, 40, 60, 1, 0, ForceMedals: 1), kept[created.Character.CharacterId]);
        Assert.Equal(new CharacterProgress(1, 40, 110, 1, 0, ForceMedals: 1),
            await characters.KeepCardAsync(match.MatchId, created.Character.CharacterId, 3, Cancel));
        Assert.Empty(await new PostgresFriendStore(source).ListAsync(created.Character.CharacterId, Cancel));
        var soulMates = new PostgresSoulMateStore(source, characters);
        Assert.Empty(await soulMates.ListAsync(created.Character.CharacterId, Cancel));
        Assert.True(await soulMates.SetBonusAsync(created.Character.CharacterId, 0, new SoulMateBonus(true, false), Cancel));
        var granted = await characters.GrantAsync(created.Character.CharacterId,
            [new ItemGrant(510_001, 1, 7, WornAs: 1, 4, 5, 6), new ItemGrant(500_001, 3, null, null, 0, 0, 0)],
            DateTimeOffset.UnixEpoch, Cancel);
        Assert.Equal(GrantOutcome.Granted, granted.Outcome);
        Assert.Equal(granted.Items, await characters.ReadItemsAsync(created.Character.CharacterId, Cancel));
        Assert.Equal(new AppearanceSlot(510_001, 4, 5, 6),
            (await characters.FindByIdAsync(created.Character.CharacterId, Cancel))!.Appearance.Slots[1]);
        var bought = await characters.BuyAsync(created.Character.CharacterId,
            new ShopRow(7001, ShopCurrency.Cash, 0, [new ShopRowItem(520_001, 1, Days: 7), new ShopRowItem(906, 3)]),
            [new ItemGrant(520_001, 1, 7, null, 0, 0, 0), new ItemGrant(906, 3, null, null, 0, 0, 0, InventoryKind.Bingo)],
            null, DateTimeOffset.UnixEpoch, Cancel);
        Assert.Equal(PurchaseOutcome.Bought, bought.Outcome);
        Assert.Contains(bought.Items, item => item.Place.Kind == InventoryKind.Bingo && item.Details.ItemId == 906);
        var card = (await characters.BuyAsync(created.Character.CharacterId,
            new ShopRow(7002, ShopCurrency.Gold, 0, [], BingoCardId: 81), [],
            new BingoRewardDefinition(BingoRewardKind.Gold, 9_000, 1, 0, 0, 0, 0), DateTimeOffset.UnixEpoch, Cancel)).Card!;
        Assert.Equal([card], await characters.ReadCardsAsync(created.Character.CharacterId, Cancel));
        Assert.True(await characters.DeleteCardAsync(created.Character.CharacterId, card.CardId, Cancel));
        var guilds = new PostgresGuildStore(source, Options.Create(new GuildOptions { MostMembers = 1 }));
        Assert.Equal(GuildOutcome.Done, (await guilds.FoundAsync(created.Character.CharacterId, "RồngVàng", Cancel)).Outcome);
        Assert.Equal(GuildOutcome.Closed, (await guilds.LeaveAsync(created.Character.CharacterId, Cancel)).Outcome);
        var rankings = new PostgresRankingStore(source);
        Assert.True(await rankings.UpdateAsync(DateTimeOffset.UnixEpoch, Cancel));
        Assert.Equal(created.Character.CharacterId, Assert.Single((await rankings.PageAsync(0, Cancel)).Rows).CharacterId);
        Assert.True(await characters.DeleteAsync(account.AccountId, created.Character.CharacterId, Cancel));
    }

    [Fact]
    public async Task AddingTheAwardWeekPreservesExistingSoulMateCounters()
    {
        await using var database = await server.DatabaseAtAsync(9, Cancel);
        await database.ExecuteAsync("""
            INSERT INTO accounts (account_id, player_id, email, hashed_password, gender) VALUES
                (1001, 1, 'alice@example.test', 'x', 1), (1002, 2, 'rory@example.test', 'x', 1);
            INSERT INTO characters (character_id, account_id, slot_index, name, name_key) VALUES
                (1001, 1001, 0, 'Alice', 'ALICE'), (1002, 1002, 0, 'Rory', 'RORY');
            INSERT INTO character_soul_mates (first_character_id, second_character_id, started_at, total_points, weekly_points)
            VALUES (1001, 1002, '2026-01-01 00:00:00+00', 600, 150);
            """, Cancel);

        await PostgresServer.UpgradeFromAsync(database, 10, Cancel);

        var source = database.Open();
        var soulMates = new PostgresSoulMateStore(source, new PostgresCharacterStore(source, ItemTable.None));
        var row = Assert.Single(await soulMates.ListAsync(1001, Cancel));
        Assert.Equal((600u, 150u), (row.TotalPoints, row.WeeklyPoints));
    }

    [Fact]
    public async Task AddingIndividualAwardsDoesNotPayAnExistingMatchAgain()
    {
        await using var database = await server.DatabaseAtAsync(10, Cancel);
        await database.ExecuteAsync("""
            INSERT INTO accounts (account_id, player_id, email, hashed_password, gender) VALUES
                (1001, 1, 'alice@example.test', 'x', 1), (1002, 2, 'rory@example.test', 'x', 1);
            INSERT INTO characters (character_id, account_id, slot_index, name, name_key, soul_points) VALUES
                (1001, 1001, 0, 'Alice', 'ALICE', 41), (1002, 1002, 0, 'Rory', 'RORY', 42);
            INSERT INTO character_soul_mates (first_character_id, second_character_id, started_at, total_points, weekly_points)
                VALUES (1001, 1002, '2026-01-01 00:00:00+00', 100, 100);
            INSERT INTO matches (match_id, room_number, channel_id, map_id, winning_team, started_at, ended_at)
                VALUES ('1c736d7d-fb1f-4bdb-b1d7-3f2317527832', 1, 11, 3, 1, '2026-01-02 00:00:00+00', '2026-01-02 00:05:00+00');
            INSERT INTO match_payments (match_id, character_id, slot, ending, won, experience, gold) VALUES
                ('1c736d7d-fb1f-4bdb-b1d7-3f2317527832', 1001, 0, 'played', TRUE, 0, 0),
                ('1c736d7d-fb1f-4bdb-b1d7-3f2317527832', 1002, 1, 'played', TRUE, 0, 0);
            """, Cancel);
        await PostgresServer.UpgradeFromAsync(database, 11, Cancel);

        var characters = new PostgresCharacterStore(database.Open(), ItemTable.None);
        var started = new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero);
        var battle = new MatchRecord(Guid.Parse("1c736d7d-fb1f-4bdb-b1d7-3f2317527832"), 1, 11, 3, null, 1, started, started.AddMinutes(5),
            [new MatchPayment(1001, 0, MatchEnding.Played, true, 0, 0), new MatchPayment(1002, 1, MatchEnding.Played, true, 0, 0)])
        {
            SoulMateAwards = [new SoulMateAward(1001, 1002, 100)],
        };
        var kept = await characters.KeepMatchAsync(battle, Cancel);
        Assert.All(kept.Values, progress => Assert.Null(progress.SoulPoints));
        Assert.Equal(41u, Assert.Single(await characters.FindByAccountAsync(1001, Cancel)).Info.SoulPoints);
        Assert.Equal(42u, Assert.Single(await characters.FindByAccountAsync(1002, Cancel)).Info.SoulPoints);
    }

    [Fact]
    public async Task DroppingTheRankColumnsKeepsEveryOtherCountAndItsLimits()
    {
        string[] counts = ["experience", "gold", "league_money", "soul_points", "wins", "losses", "force_medals", "kill_medals", "support_medals"];
        await using var database = await server.DatabaseAtAsync(21, Cancel);
        await database.ExecuteAsync($"""
            INSERT INTO accounts (account_id, player_id, email, hashed_password, gender) VALUES (1001, 1, 'alice@example.test', 'x', 1);
            INSERT INTO characters (character_id, account_id, slot_index, name, name_key, rank_placement, rank_score, {string.Join(", ", counts)})
                VALUES (1001, 1001, 0, 'Alice', 'ALICE', 7, 8, {string.Join(", ", counts.Select((_, index) => index + 1))});
            """, Cancel);

        await PostgresServer.UpgradeFromAsync(database, 22, Cancel);

        var info = (await new PostgresCharacterStore(database.Open(), ItemTable.None).FindByIdAsync(1001, Cancel))!.Info;
        Assert.Equal([1u, 2u, 3u, 4u, 5u, 6u, 7u, 8u, 9u],
            [info.CurrentExperience, info.Gold, info.LeagueMoney, info.SoulPoints, info.Wins, info.Losses, info.ForceMedals, info.KillMedals, info.SupportMedals]);
        Assert.Equal((0u, 0u), (info.RankPlacement, info.RankScore));
        foreach (var count in counts)
        {
            foreach (var value in (long[])[-1, uint.MaxValue + 1L])
            {
                var refusal = await Assert.ThrowsAsync<Npgsql.PostgresException>(
                    () => database.ExecuteAsync($"UPDATE characters SET {count} = {value}", Cancel));
                Assert.Equal((Npgsql.PostgresErrorCodes.CheckViolation, "counts_fit_the_client"), (refusal.SqlState, refusal.ConstraintName));
            }
        }

        foreach (var dropped in (string[])["rank_placement", "rank_score"])
        {
            var refusal = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => database.ExecuteAsync($"SELECT {dropped} FROM characters", Cancel));
            Assert.Equal(Npgsql.PostgresErrorCodes.UndefinedColumn, refusal.SqlState);
        }
    }

    [Fact]
    public async Task ADatabaseOlderThanThisCodeNeedsStopsTheServerAndSaysWhatBothAre()
    {
        await using var database = await server.NewDatabaseAsync(Cancel);
        await database.ExecuteAsync(
            $"DELETE FROM flyway_schema_history WHERE version::int >= {SchemaCheck.RequiredVersion}", Cancel);

        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => Check(database.Open()).StartAsync(Cancel));

        Assert.Contains($"at migration V{SchemaCheck.RequiredVersion - 1},", refusal.Message, StringComparison.Ordinal);
        Assert.Contains($"needs V{SchemaCheck.RequiredVersion}", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADatabaseNewerThanThisCodeIsAccepted()
    {
        await using var database = await server.NewDatabaseAsync(Cancel);
        var source = database.Open();
        var newer = (await SchemaCheck.AppliedVersionAsync(source, Cancel))!.Value + 1;
        await database.ExecuteAsync(Recorded(newer, success: true), Cancel);

        Assert.Equal(newer, await SchemaCheck.AppliedVersionAsync(source, Cancel));
        await Check(source).StartAsync(Cancel);
    }

    [Fact]
    public async Task AMigrationThatFailedIsNotCounted()
    {
        await using var database = await server.NewDatabaseAsync(Cancel);
        await database.ExecuteAsync($"DELETE FROM flyway_schema_history WHERE version::int >= {SchemaCheck.RequiredVersion}", Cancel);
        await database.ExecuteAsync(Recorded(SchemaCheck.RequiredVersion, success: false), Cancel);

        await Assert.ThrowsAsync<InvalidOperationException>(() => Check(database.Open()).StartAsync(Cancel));
    }

    [Fact]
    public async Task ADatabaseFlywayNeverRanOnStopsTheServer()
    {
        await using var database = await server.NewDatabaseAsync(Cancel);
        await database.ExecuteAsync("DROP TABLE flyway_schema_history", Cancel);
        var source = database.Open();

        Assert.Null(await SchemaCheck.AppliedVersionAsync(source, Cancel));
        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => Check(source).StartAsync(Cancel));
        Assert.Contains("no schema", refusal.Message, StringComparison.Ordinal);
    }

    private static SchemaCheck Check(Npgsql.NpgsqlDataSource source) => new(source, NullLogger<SchemaCheck>.Instance);

    // A row as Flyway writes one for a migration it ran.
    private static string Recorded(int version, bool success) =>
        "INSERT INTO flyway_schema_history " +
        "(installed_rank, version, description, type, script, installed_by, execution_time, success) " +
        $"SELECT coalesce(max(installed_rank), 0) + 1, '{version}', 'a later change', 'SQL', 'V{version}__a_later_change.sql', current_user, 0, {(success ? "true" : "false")} " +
        "FROM flyway_schema_history";
}
