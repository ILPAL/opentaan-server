using Npgsql;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Inventories;
using OpenTaan.GameServer.Matches;
using OpenTaan.GameServer.Rankings;
using OpenTaan.GameServer.Storage;
using OpenTaan.Protocol.Accounts;
using OpenTaan.Protocol.Characters;
using OpenTaan.Protocol.Rankings;

namespace OpenTaan.Tests.Storage;

/// <summary>What a ranking store must do, exercised against both, races with matches and deletions included.</summary>
public abstract class RankingStoreTests
{
    private const uint FirstAccount = 1001;

    protected static CancellationToken Cancel => TestContext.Current.CancellationToken;

    protected RankingClock Clock { get; } = new();

    protected abstract Task<Stores> NewStoresAsync();

    protected abstract Task GivenAccountsAsync(IEnumerable<uint> accountIds);

    /// <summary>The ranking as a server starting again would read it.</summary>
    protected abstract IRankingStore Reopen(Stores stores);

    [Fact]
    public async Task LevelComesFirstThenExperienceThenForceKillAndSupportMedalsThenAge()
    {
        var stores = await NewStoresAsync();

        // Each comes after the one above it by the one thing it has less of, whatever else it has
        // more of. They are created from the last to the first, but for the two that tie.
        Standing[] ranked =
        [
            new(Level: 9, Experience: 0, Force: 0, Kill: 0, Support: 0),
            new(Level: 8, Experience: 700, Force: 0, Kill: 0, Support: 0),
            new(Level: 8, Experience: 600, Force: 3, Kill: 0, Support: 0),
            new(Level: 8, Experience: 600, Force: 2, Kill: 5, Support: 0),
            new(Level: 8, Experience: 600, Force: 2, Kill: 4, Support: 7),
            new(Level: 8, Experience: 600, Force: 2, Kill: 4, Support: 6),
            new(Level: 8, Experience: 600, Force: 2, Kill: 4, Support: 6),
            new(Level: 7, Experience: 9_999, Force: 9, Kill: 9, Support: 9),
        ];
        int[] creation = [7, 5, 6, 4, 3, 2, 1, 0];
        var created = await PlayersAsync(stores, [.. creation.Select(index => ranked[index])]);
        var expected = creation.Zip(created).OrderBy(pair => pair.First).Select(pair => pair.Second.CharacterId);

        Assert.True(await stores.Rankings.UpdateAsync(Clock.GetUtcNow(), Cancel));

        var page = await Reopen(stores).PageAsync(0, Cancel);
        Assert.Equal(expected, page.Rows.Select(row => row.CharacterId));
        Assert.Equal(Enumerable.Range(1, ranked.Length), page.Rows.Select(row => row.Place));
        Assert.Equal(ranked.Select(standing => standing.Experience), page.Rows.Select(row => (uint?)row.Experience));
        Assert.All(page.Rows, row => Assert.Equal((null, 0), (row.PreviousPlace, row.PlacesGained)));
    }

    [Fact]
    public async Task BeforeItsFirstUpdateTheRankingHasOneEmptyPage()
    {
        var stores = await NewStoresAsync();
        var kimi = Assert.Single(await PlayersAsync(stores, [new Standing(3)]));

        foreach (var page in (uint[])[0, 1, PqGetUserRanking.LastPage])
        {
            var shown = await stores.Rankings.PageAsync(page, Cancel);
            Assert.Equal((0u, 1u), (shown.Page, shown.Pages));
            Assert.Empty(shown.Rows);
        }

        Assert.Null(await stores.Rankings.FindAsync(kimi.CharacterId, Cancel));
        Assert.Null(await stores.Rankings.FindByNameAsync(kimi.Name, Cancel));
        Assert.Null(await stores.Rankings.FindByPlaceAsync(1, Cancel));
        Assert.Equal((0u, 0u), await CarriedAsync(stores, kimi));
    }

    [Fact]
    public async Task AnUpdateIsMadeOnceForEachTimeItIsDue()
    {
        var stores = await NewStoresAsync();
        var players = await PlayersAsync(stores, [new Standing(3), new Standing(2)]);
        var due = Clock.GetUtcNow();
        Clock.Advance(TimeSpan.FromMinutes(5));
        Assert.True(await stores.Rankings.UpdateAsync(due, Cancel));
        await EarnAsync(stores, (players[1], 5_000));

        // Made at that time or since, it is not made again, also by a server that starts then.
        Clock.Advance(TimeSpan.FromHours(23));
        Assert.False(await stores.Rankings.UpdateAsync(due, Cancel));
        Assert.False(await Reopen(stores).UpdateAsync(due.AddMinutes(5), Cancel));
        Assert.Equal((int[])[1, 2], await PlacesAsync(stores, players));

        // A second later was not covered by it.
        Assert.True(await Reopen(stores).UpdateAsync(due.AddMinutes(5).AddSeconds(1), Cancel));
        Assert.Equal((int[])[2, 1], await PlacesAsync(stores, players));
    }

    [Fact]
    public async Task EachUpdateSaysHowManyPlacesACharacterRoseOrFell()
    {
        var stores = await NewStoresAsync();
        var players = await PlayersAsync(stores, [new Standing(5), new Standing(4), new Standing(3)]);
        await UpdateAsync(stores);

        await EarnAsync(stores, (players[2], 50_000));
        var newcomer = Assert.Single(await PlayersAsync(stores, [new Standing(2)], from: 3));
        await UpdateAsync(stores);

        Assert.Equal([(2, 1, -1), (3, 2, -1), (1, 3, 2)], await MovesAsync(stores, players));
        var ranked = (await stores.Rankings.FindAsync(newcomer.CharacterId, Cancel))!;
        Assert.Equal((4, null, 0), (ranked.Place, ranked.PreviousPlace, ranked.PlacesGained));

        // It is told against the update before, not the first.
        await UpdateAsync(stores);
        Assert.Equal([(2, 2, 0), (3, 3, 0), (1, 1, 0), (4, 4, 0)], await MovesAsync(stores, [.. players, newcomer]));
    }

    [Fact]
    public async Task UntilTheNextUpdateTheRankingKeepsWhatItFoundAndCharactersCarryIt()
    {
        var stores = await NewStoresAsync();
        var players = await PlayersAsync(stores, [new Standing(5), new Standing(4)]);
        await UpdateAsync(stores);
        var before = await stores.Rankings.PageAsync(0, Cancel);

        await EarnAsync(stores, (players[1], 50_000));

        Assert.Equal(before.Rows, (await Reopen(stores).PageAsync(0, Cancel)).Rows);
        Assert.Equal((2u, players[1].Info.CurrentExperience), await CarriedAsync(stores, players[1]));
        Assert.Equal((1u, players[0].Info.CurrentExperience), await CarriedAsync(stores, players[0]));
        Assert.Equal([5, 4], before.Rows.Select(row => (int)row.Level));

        await UpdateAsync(stores);
        Assert.Equal((1u, players[1].Info.CurrentExperience + 50_000), await CarriedAsync(stores, players[1]));
        var carried = Assert.Single(await stores.Characters.FindByAccountAsync(players[1].AccountId, Cancel));
        Assert.Equal(1u, carried.Info.RankPlacement);
    }

    [Fact]
    public async Task APageHoldsTenAndPastTheLastTheLastIsShown()
    {
        var stores = await NewStoresAsync();
        var players = await PlayersAsync(stores, [.. Enumerable.Repeat(new Standing(1), 10)]);
        await UpdateAsync(stores);
        Assert.Equal((0u, 1u, 10), await ShownAsync(stores, 1));

        var more = await PlayersAsync(stores, [.. Enumerable.Repeat(new Standing(1), 13)], from: 10);
        await UpdateAsync(stores);

        Assert.Equal((0u, 3u, 10), await ShownAsync(stores, 0));
        Assert.Equal((1u, 3u, 10), await ShownAsync(stores, 1));
        Assert.Equal((2u, 3u, 3), await ShownAsync(stores, 2));
        Assert.Equal((2u, 3u, 3), await ShownAsync(stores, 3));
        Assert.Equal((2u, 3u, 3), await ShownAsync(stores, PqGetUserRanking.LastPage));

        var second = await stores.Rankings.PageAsync(1, Cancel);
        Assert.Equal(Enumerable.Range(11, 10), second.Rows.Select(row => row.Place));
        Assert.All(second.Rows, row => Assert.Equal(1u, row.Page));
        Assert.Equal((0u, 2u), (await PageOfAsync(stores, players[9]), await PageOfAsync(stores, more[10])));
    }

    [Fact]
    public async Task ACharacterIsFoundByTheNameItHasNowOrByItsPlace()
    {
        var stores = await NewStoresAsync();
        var players = await PlayersAsync(stores, [new Standing(5), new Standing(4), new Standing(3)]);
        await UpdateAsync(stores);

        await RenameAsync(stores, players[1], "RồngVàng");

        // Names that differ only in case are one name, in Vietnamese too.
        var found = (await stores.Rankings.FindByNameAsync("rỒNGvàng", Cancel))!;
        Assert.Equal((players[1].CharacterId, "RồngVàng", 2), (found.CharacterId, found.Name, found.Place));
        Assert.Null(await stores.Rankings.FindByNameAsync(players[1].Name, Cancel));
        Assert.Equal(found, await stores.Rankings.FindByPlaceAsync(2, Cancel));
        Assert.Equal(found, await stores.Rankings.FindAsync(players[1].CharacterId, Cancel));
        foreach (var place in (uint[])[0, 4, int.MaxValue, uint.MaxValue])
        {
            Assert.Null(await stores.Rankings.FindByPlaceAsync(place, Cancel));
        }

        // Nor does what is no name at all find anyone, whatever a client sends as one.
        foreach (var name in (string[])["", "Rồng Vàng", "Rồng\0Vàng", new string('R', 5_000)])
        {
            Assert.Null(await stores.Rankings.FindByNameAsync(name, Cancel));
        }

        // One made since the update is not in the ranking yet.
        var newcomer = Assert.Single(await PlayersAsync(stores, [new Standing(9)], from: 3));
        Assert.Null(await stores.Rankings.FindByNameAsync(newcomer.Name, Cancel));
    }

    [Fact]
    public async Task ADeletedCharactersPlaceStaysEmptyUntilTheNextUpdate()
    {
        var stores = await NewStoresAsync();
        var players = await PlayersAsync(stores, [.. Enumerable.Repeat(new Standing(1), 12)]);
        await UpdateAsync(stores);

        await DeleteAsync(stores, players[1]);
        await DeleteAsync(stores, players[11]);

        Assert.Null(await stores.Rankings.FindByPlaceAsync(2, Cancel));
        Assert.Equal((0u, 2u, 9), await ShownAsync(stores, 0));
        Assert.Equal((1u, 2u, 1), await ShownAsync(stores, 1));

        await UpdateAsync(stores);
        Assert.Equal((0u, 1u, 10), await ShownAsync(stores, 1));
        Assert.Equal((2, 3, 1), Assert.Single(await MovesAsync(stores, [players[2]])));
    }

    [Fact]
    public async Task OfUpdatesBegunAtOnceForOneTimeOneIsMade()
    {
        var stores = await NewStoresAsync();
        var players = await PlayersAsync(stores, [new Standing(3), new Standing(2), new Standing(1)]);
        await UpdateAsync(stores);
        await EarnAsync(stores, (players[2], 50_000));
        Clock.Advance(TimeSpan.FromDays(1));
        var due = Clock.GetUtcNow();

        var made = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(async () => await Reopen(stores).UpdateAsync(due, Cancel))));

        // A second one would have put each place in the place of the one before it.
        Assert.Single(made, wasMade => wasMade);
        Assert.Equal([(2, 1, -1), (3, 2, -1), (1, 3, 2)], await MovesAsync(stores, players));
    }

    [Fact]
    public async Task UpdatesAmongMatchesCreationsAndDeletionsLeaveEveryCharacterOnePlace()
    {
        const int Rounds = 12;
        const int Matches = 36;
        var stores = await NewStoresAsync();
        var staying = await PlayersAsync(stores, [.. Enumerable.Repeat(new Standing(1), 6)]);
        var leaving = await PlayersAsync(stores, [.. Enumerable.Repeat(new Standing(1), Rounds)], from: 6);
        await GivenAccountsAsync(Enumerable.Range(100, Rounds).Select(offset => FirstAccount + (uint)offset));
        await UpdateAsync(stores);
        Clock.Advance(TimeSpan.FromHours(1));

        await Task.WhenAll(
            RepeatAsync(Rounds, async round => Assert.True(await stores.Rankings.UpdateAsync(Clock.Tick(), Cancel))),
            RepeatAsync(Matches, round => EarnAsync(stores, (staying[round % 6], 10), (staying[(round + 3) % 6], 20))),
            RepeatAsync(Rounds, round => DeleteAsync(stores, leaving[Rounds - 1 - round])),
            RepeatAsync(Rounds, round => PlayerAsync(stores, 100 + round, new Standing(1))));

        await UpdateAsync(stores);
        var ranking = new List<RankedCharacter>();
        for (var page = 0u; page < 2; page++)
        {
            ranking.AddRange((await stores.Rankings.PageAsync(page, Cancel)).Rows);
        }

        Assert.Equal(Enumerable.Range(1, 6 + Rounds), ranking.Select(row => row.Place));
        Assert.Equal(6 + Rounds, ranking.Select(row => row.CharacterId).Distinct().Count());
        Assert.DoesNotContain(ranking, row => leaving.Any(gone => gone.CharacterId == row.CharacterId));
        Assert.All(staying, player => Assert.Equal(Matches / 6 * 30u, ranking.Single(row => row.CharacterId == player.CharacterId).Experience));
    }

    private static Task RepeatAsync(int times, Func<int, Task> act) => Task.Run(async () =>
    {
        for (var round = 0; round < times; round++)
        {
            await act(round);
        }
    });

    protected async Task UpdateAsync(Stores stores)
    {
        Clock.Advance(TimeSpan.FromDays(1));
        Assert.True(await stores.Rankings.UpdateAsync(Clock.GetUtcNow(), Cancel));
    }

    // Characters named Player1001 on, one to an account, from the account at an offset.
    protected async Task<Character[]> PlayersAsync(Stores stores, IReadOnlyList<Standing> standings, int from = 0)
    {
        await GivenAccountsAsync(standings.Select((_, index) => FirstAccount + (uint)(from + index)));
        var players = new List<Character>();
        foreach (var standing in standings)
        {
            players.Add(await PlayerAsync(stores, from + players.Count, standing));
        }

        return [.. players];
    }

    private static async Task<Character> PlayerAsync(Stores stores, int offset, Standing standing)
    {
        var account = FirstAccount + (uint)offset;
        var bar = LevelTable.BarAt(standing.Level)!.Value;
        var name = $"Player{account}";
        var created = await stores.Characters.CreateAsync(account, name, id => new Character(
            account,
            new CharacterInfo(id, name, standing.Level, standing.Experience ?? bar.Floor, bar.Floor, bar.Ceiling, 0, Gender.Male, 0, 0, 0, 0, 0, 0,
                standing.Force, standing.Kill, standing.Support, string.Empty),
            Character.AppearanceOf(Gender.Male, id, standing.Level, new AppearanceSlot[AppearanceSlot.Count])), Cancel);
        Assert.Equal(CharacterCreationOutcome.Created, created.Outcome);
        return created.Character!;
    }

    // A match that pays its characters experience and nothing else.
    private async Task EarnAsync(Stores stores, params (Character Character, uint Experience)[] earned) =>
        await stores.Characters.KeepMatchAsync(new MatchRecord(Guid.NewGuid(), 1, 11, 3, null, 1, Clock.GetUtcNow(), Clock.GetUtcNow(),
            [.. earned.Select((each, slot) => new MatchPayment(each.Character.CharacterId, (byte)slot, MatchEnding.Played, true, each.Experience, 0))]), Cancel);

    private static async Task DeleteAsync(Stores stores, Character character) =>
        Assert.Equal(CharacterDeletion.Deleted, await stores.Characters.DeleteWithStatusAsync(character.AccountId, character.CharacterId, Cancel));

    // Renames a character as a player does, with an item that does it.
    private async Task RenameAsync(Stores stores, Character character, string name)
    {
        const uint RenameCard = 590_001;
        var items = (IInventoryStore)stores.Characters;
        var granted = await items.GrantAsync(character.CharacterId, [new ItemGrant(RenameCard, 1, null, null, 0, 0, 0)], Clock.GetUtcNow(), Cancel);
        var card = Assert.Single(granted.Items);
        var renamed = await items.RenameAsync(character.CharacterId, new UsedItem(card.ItemUid, card.Place.Kind, RenameCard), name, Clock.GetUtcNow(), Cancel);
        Assert.Equal(RenameOutcome.Renamed, renamed.Outcome);
    }

    // The place and the experience the character is sent with.
    private static async Task<(uint Place, uint Experience)> CarriedAsync(Stores stores, Character character)
    {
        var info = (await stores.Characters.FindByIdAsync(character.CharacterId, Cancel))!.Info;
        return (info.RankPlacement, info.RankScore);
    }

    private static async Task<(uint Page, uint Pages, int Rows)> ShownAsync(Stores stores, uint page)
    {
        var shown = await stores.Rankings.PageAsync(page, Cancel);
        return (shown.Page, shown.Pages, shown.Rows.Count);
    }

    private static async Task<uint> PageOfAsync(Stores stores, Character character) =>
        (await stores.Rankings.FindAsync(character.CharacterId, Cancel))!.Page;

    private static async Task<int[]> PlacesAsync(Stores stores, IEnumerable<Character> players) =>
        [.. (await RankedAsync(stores, players)).Select(ranked => ranked.Place)];

    private static async Task<(int Place, int Previous, int Gained)[]> MovesAsync(Stores stores, IEnumerable<Character> players) =>
        [.. (await RankedAsync(stores, players)).Select(ranked => (ranked.Place, ranked.PreviousPlace!.Value, ranked.PlacesGained))];

    private static async Task<List<RankedCharacter>> RankedAsync(Stores stores, IEnumerable<Character> players)
    {
        var ranked = new List<RankedCharacter>();
        foreach (var player in players)
        {
            ranked.Add((await stores.Rankings.FindAsync(player.CharacterId, Cancel))!);
        }

        return ranked;
    }

    // What the ranking goes by. With no experience given, a character is at the start of its level.
    protected sealed record Standing(ushort Level, uint? Experience = null, uint Force = 0, uint Kill = 0, uint Support = 0);

    protected sealed record Stores(ICharacterStore Characters, IRankingStore Rankings);

    protected sealed class RankingClock : TimeProvider
    {
        private readonly Lock _lock = new();
        private DateTimeOffset _now = new(2026, 1, 15, 3, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow()
        {
            lock (_lock)
            {
                return _now;
            }
        }

        public void Advance(TimeSpan elapsed)
        {
            lock (_lock)
            {
                _now += elapsed;
            }
        }

        // A second later, which is then the time.
        public DateTimeOffset Tick()
        {
            lock (_lock)
            {
                return _now += TimeSpan.FromSeconds(1);
            }
        }
    }
}

public sealed class InMemoryRankingStoreTests : RankingStoreTests
{
    protected override Task<Stores> NewStoresAsync()
    {
        var characters = new InMemoryCharacterStore();
        return Task.FromResult(new Stores(characters, new InMemoryRankingStore(characters, Clock)));
    }

    protected override Task GivenAccountsAsync(IEnumerable<uint> accountIds) => Task.CompletedTask;

    protected override IRankingStore Reopen(Stores stores) => stores.Rankings;
}

[Collection(nameof(PostgresServer))]
public sealed class PostgresRankingStoreTests(PostgresServer server) : RankingStoreTests, IAsyncDisposable
{
    private TestDatabase? _database;

    [Fact]
    public async Task TheDatabaseItselfKeepsOneCharacterToAPlace()
    {
        var stores = await NewStoresAsync();
        await PlayersAsync(stores, [new Standing(3), new Standing(2)]);
        await UpdateAsync(stores);

        await RefusedAsync(PostgresErrorCodes.UniqueViolation, "UPDATE character_ranks SET place = 1");
        await RefusedAsync(PostgresErrorCodes.CheckViolation, "UPDATE character_ranks SET place = place - 1");
        await RefusedAsync(PostgresErrorCodes.CheckViolation, "INSERT INTO ranking_updates (ranking, updated_at) VALUES ('teams', now())");
    }

    protected override async Task<Stores> NewStoresAsync()
    {
        _database = await server.NewDatabaseAsync(Cancel);
        var source = _database.Open();
        return new Stores(new PostgresCharacterStore(source, ItemTable.None), new PostgresRankingStore(source, Clock));
    }

    protected override async Task GivenAccountsAsync(IEnumerable<uint> accountIds)
    {
        foreach (var accountId in accountIds)
        {
            await _database!.ExecuteAsync(
                "INSERT INTO accounts (account_id, player_id, email, hashed_password, gender) " +
                $"VALUES ({accountId}, {accountId}, 'ranked{accountId}@example.test', 'x', 1)", Cancel);
        }
    }

    protected override IRankingStore Reopen(Stores stores) => new PostgresRankingStore(_database!.Open(), Clock);

    public async ValueTask DisposeAsync()
    {
        if (_database is not null)
        {
            await _database.DisposeAsync();
        }
    }

    private async Task RefusedAsync(string code, string sql)
    {
        var refusal = await Assert.ThrowsAsync<PostgresException>(() => _database!.ExecuteAsync(sql, Cancel));
        Assert.Equal(code, refusal.SqlState);
    }
}
