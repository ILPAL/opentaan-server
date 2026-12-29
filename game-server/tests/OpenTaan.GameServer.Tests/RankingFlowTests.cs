using OpenTaan.GameServer;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Matches;
using OpenTaan.GameServer.Rankings;
using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol;
using OpenTaan.Protocol.Accounts;
using OpenTaan.Protocol.Agents;
using OpenTaan.Protocol.Characters;
using OpenTaan.Protocol.Rankings;

namespace OpenTaan.Tests.GameServer;

public sealed partial class GameListenerTests
{
    [Fact]
    public async Task OpeningTheRankingShowsThePlayersPlaceAndThePageItIsOn()
    {
        await using var ranking = await RankingPageAsync(others: 22);
        await ranking.UpdateAsync();

        // As the client asks when its page opens, and then for the page it is told of.
        Assert.Equal(new PrRankingTotal(RankingKind.Characters, 3), await ranking.AskAsync(new PqRankingTotal(RankingKind.Characters), PrRankingTotal.TryRead));
        Assert.Equal(new PrRankingTotal(RankingKind.Teams, 0), await ranking.AskAsync(new PqRankingTotal(RankingKind.Teams), PrRankingTotal.TryRead));
        var own = await ranking.AskAsync(new PqGetUserRank(ranking.CharacterId), PrGetUserRank.TryRead);
        Assert.Equal(new PrGetUserRank(0, new UserRank(23, "Linh", 0, ranking.CharacterId, 0, 1), 2), own);

        var page = await ranking.PageAsync(own.Page);

        Assert.Equal((2u, 3), (page.Page, page.Rows.Count));
        Assert.Equal([21, 22, 23], page.Rows.Select(row => row.Place));
        Assert.Equal(own.Row, page.Rows[2]);
        await ranking.CheckQuietAsync();
    }

    [Fact]
    public async Task APlayerNotRankedYetIsShownSoWhateverCharacterItsClientNames()
    {
        await using var ranking = await RankingPageAsync(others: 2);

        // Before the first update there is one page, with no one on it.
        var unranked = new PrGetUserRank(0, new UserRank(UserRank.NotRanked, string.Empty, 0, ranking.CharacterId, 0, 0), 0);
        Assert.Equal(unranked, await ranking.AskAsync(new PqGetUserRank(ranking.CharacterId), PrGetUserRank.TryRead));
        Assert.Equal(new PrGetUserRanking(0, []), await ranking.PageAsync(0, pages: 1));

        // The first of the others is ranked first, but the place shown is always the player's own.
        await ranking.UpdateAsync();
        var own = await ranking.AskAsync(new PqGetUserRank(ranking.Others[0].CharacterId), PrGetUserRank.TryRead);
        Assert.Equal((3, ranking.CharacterId), (own.Row.Place, own.Row.CharacterId));
    }

    [Fact]
    public async Task EveryPageButtonShowsAPageThereIs()
    {
        await using var ranking = await RankingPageAsync(others: 22);
        await ranking.UpdateAsync();

        Assert.Equal(Enumerable.Range(1, 10), (await ranking.PageAsync(0)).Rows.Select(row => row.Place));
        Assert.Equal(Enumerable.Range(11, 10), (await ranking.PageAsync(1)).Rows.Select(row => row.Place));
        var last = await ranking.PageAsync(2);

        // The last page's button, and going on from it.
        Assert.Equal(last, await ranking.PageAsync(PqGetUserRanking.LastPage));
        Assert.Equal(last, await ranking.PageAsync(3));
        await ranking.CheckQuietAsync();
    }

    [Fact]
    public async Task ARowSaysHowTheCharacterWasRankedAndHowFarItMoved()
    {
        await using var ranking = await RankingPageAsync(others: 3);
        await ranking.UpdateAsync();
        await ranking.EarnAsync(ranking.Others[2], 100_000);
        await ranking.UpdateAsync();
        await ranking.EarnAsync(ranking.Others[2], 100_000);

        var rows = (await ranking.PageAsync(0, pages: 1)).Rows;

        var risen = ranking.Others[2].Info.CurrentExperience + 100_000;
        Assert.Equal(new UserRank(1, ranking.Others[2].Name, 2, ranking.Others[2].CharacterId, risen, LevelTable.LevelOf(risen)), rows[0]);
        Assert.Equal([2, -1, -1, 0], rows.Select(row => row.PlacesGained));
    }

    [Fact]
    public async Task ASearchShowsThePageTheCharacterIsOnBeforeItMarksItsRow()
    {
        await using var ranking = await RankingPageAsync(others: 22);
        await ranking.UpdateAsync();
        var third = await ranking.PageAsync(2);
        var second = await ranking.PageAsync(1);

        // By name, in any case and with spaces around it, and by place.
        Assert.Equal((third, (byte)2), await ranking.FoundAsync(RankingSearchBy.CharacterName, name: " LINH "));
        Assert.Equal((second, (byte)4), await ranking.FoundAsync(RankingSearchBy.CharacterPlace, place: 15));

        // A place left empty moves the rows after it up, so a row is not where its place would be.
        await ranking.DeleteAsync(ranking.Others[11]);
        var (page, row) = await ranking.FoundAsync(RankingSearchBy.CharacterPlace, place: 15);
        Assert.Equal((9, 3, 15), (page.Rows.Count, row, page.Rows[row].Place));
        await ranking.CheckQuietAsync();
    }

    [Fact]
    public async Task ASearchThatFindsNoOneSaysSoAndShowsNoPage()
    {
        await using var ranking = await RankingPageAsync(others: 2);
        await ranking.UpdateAsync();

        foreach (var name in (string[])["Khác", "", "Li", "Rồng\0", new string('R', 2_000)])
        {
            Assert.Equal(new PrUserRankingSearch(RankingSearchResult.NotFound, 0),
                await ranking.AskAsync(new PqUserRankingSearch(RankingSearchBy.CharacterName, 1, name), PrUserRankingSearch.TryRead));
        }

        foreach (var place in (uint[])[0, 4, uint.MaxValue])
        {
            Assert.Equal(new PrUserRankingSearch(RankingSearchResult.NoSuchPlace, 0),
                await ranking.AskAsync(new PqUserRankingSearch(RankingSearchBy.CharacterPlace, place, "Linh"), PrUserRankingSearch.TryRead));
        }

        // There are no teams to find, and nothing to search by in what no client sends.
        foreach (var by in (RankingSearchBy[])[RankingSearchBy.TeamName, RankingSearchBy.TeamPlace])
        {
            Assert.Equal(new PrTeamRankingSearch(RankingSearchResult.NotFound, 0),
                await ranking.AskAsync(new PqUserRankingSearch(by, 1, "Linh"), PrTeamRankingSearch.TryRead));
        }

        Assert.Equal(new PrUserRankingSearch(RankingSearchResult.NotFound, 0),
            await ranking.AskAsync(new PqUserRankingSearch((RankingSearchBy)9, 1, "Linh"), PrUserRankingSearch.TryRead));
        await ranking.CheckQuietAsync();
    }

    [Fact]
    public async Task ACharacterThatLeavesItsPageAsItIsSearchedForIsNotMarked()
    {
        await using var ranking = await RankingPageAsync(others: 11);
        await ranking.UpdateAsync();

        // Found last, it is first before its page is read.
        ranking.Store.BeforePage = async () =>
        {
            ranking.Store.BeforePage = null;
            await ranking.EarnAsync(ranking.Player, 500_000);
            await ranking.UpdateAsync();
        };

        Assert.Equal(new PrUserRankingSearch(RankingSearchResult.NotFound, 0),
            await ranking.AskAsync(new PqUserRankingSearch(RankingSearchBy.CharacterName, 0, "Linh"), PrUserRankingSearch.TryRead));
        Assert.Equal((byte)0, (await ranking.FoundAsync(RankingSearchBy.CharacterName, name: "Linh", pages: 2)).Row);
    }

    [Fact]
    public async Task ACharacterPickedIsShownAsItWasRankedWithItsMedalsAndLooksOfNow()
    {
        await using var ranking = await RankingPageAsync(others: 2);
        var picked = ranking.Others[1];
        await ranking.UpdateAsync();
        await ranking.EarnAsync(picked, 300_000, new MedalAwards(1, 0, 1));
        var now = (await ranking.Characters.FindByIdAsync(picked.CharacterId, TestContext.Current.CancellationToken))!;
        Assert.NotEqual(picked.Info.Level, now.Info.Level);

        var shown = await ranking.AskAsync(new PqRankUserInfo(picked.CharacterId), PrRankUserInfo.TryRead);

        // Its level, experience and place are those of its row, and there is no team to show.
        var row = (await ranking.PageAsync(0, pages: 1)).Rows[1];
        Assert.Equal((row.Level, row.Experience, (uint)row.Place), (shown.Character!.Level, shown.Character.RankScore, shown.Character.RankPlacement));
        Assert.Equal(new PrRankUserInfo(now.Info with { Level = picked.Info.Level }, now.Appearance, string.Empty, 0), shown);
        Assert.Equal((1u, 0u, 1u), (shown.Character.ForceMedals, shown.Character.KillMedals, shown.Character.SupportMedals));

        await ranking.DeleteAsync(picked);
        foreach (var characterId in (uint[])[picked.CharacterId, 0, uint.MaxValue])
        {
            Assert.Equal(PrRankUserInfo.NotFound, await ranking.AskAsync(new PqRankUserInfo(characterId), PrRankUserInfo.TryRead));
        }

        await ranking.CheckQuietAsync();
    }

    [Fact]
    public async Task ARankingThatCannotBeReadIsAnsweredWithNothingToShowAndIsThereAgainAfter()
    {
        await using var ranking = await RankingPageAsync(others: 2);
        await ranking.UpdateAsync();

        ranking.Store.Fails = true;
        Assert.Equal(new PrRankingTotal(RankingKind.Characters, 0), await ranking.AskAsync(new PqRankingTotal(RankingKind.Characters), PrRankingTotal.TryRead));
        Assert.Equal(UserRank.NotRanked, (await ranking.AskAsync(new PqGetUserRank(ranking.CharacterId), PrGetUserRank.TryRead)).Row.Place);
        Assert.Equal(new PrGetUserRanking(0, []), await ranking.AskAsync(new PqGetUserRanking(0), PrGetUserRanking.TryRead));
        Assert.Equal(new PrUserRankingSearch(RankingSearchResult.NotFound, 0),
            await ranking.AskAsync(new PqUserRankingSearch(RankingSearchBy.CharacterName, 0, "Linh"), PrUserRankingSearch.TryRead));

        ranking.Store.Fails = false;
        Assert.Equal(3, (await ranking.PageAsync(0, pages: 1)).Rows.Count);
        await ranking.CheckQuietAsync();
    }

    // A server with some characters nobody plays, each of a lower level than the one before, and
    // a player of a new one, Linh, below them all, in the lobby with its messenger open.
    private static async Task<RankingPageOpen> RankingPageAsync(int others)
    {
        var characters = new InMemoryCharacterStore();
        var made = new List<Character>();
        for (var index = 0; index < others; index++)
        {
            var account = 9001 + (uint)index;
            var level = (ushort)(30 - index);
            var bar = LevelTable.BarAt(level)!.Value;
            made.Add((await characters.CreateAsync(account, $"Player{account}", id => new Character(
                account,
                new CharacterInfo(id, $"Player{account}", level, bar.Floor + 5, bar.Floor, bar.Ceiling, 0, Gender.Male, 0, 0, 0, 0, 0, 0, 0, 0, 0, string.Empty),
                Character.AppearanceOf(Gender.Male, id, level, new AppearanceSlot[AppearanceSlot.Count])), TestContext.Current.CancellationToken)).Character!);
        }

        var store = new FailingRankingStore(new InMemoryRankingStore(characters));
        var server = await RunningServer.StartAsync(new GameServerOptions(), requireRegistration: false, characterStore: characters, rankingStore: store);
        var game = await server.ConnectAsync();
        var login = await EnterMessengerLobbyAsync(game, "Linh");
        var messenger = await BindMessengerAndReadMailAsync(server, game, login);
        var player = (await characters.FindByIdAsync(login.CharacterId, TestContext.Current.CancellationToken))!;
        return new RankingPageOpen(server, game, messenger, characters, store, player, made);
    }

    private sealed record RankingPageOpen(
        RunningServer Server,
        LoopbackClient Game,
        LoopbackClient Messenger,
        InMemoryCharacterStore Characters,
        FailingRankingStore Store,
        Character Player,
        IReadOnlyList<Character> Others) : IAsyncDisposable
    {
        public uint CharacterId => Player.CharacterId;

        public async Task UpdateAsync()
        {
            // Due a moment after the last, whatever the time that one was made at.
            await Task.Delay(1, TestContext.Current.CancellationToken);
            Assert.True(await Store.UpdateAsync(DateTimeOffset.UtcNow, TestContext.Current.CancellationToken));
        }

        // Asks on the messenger, and is answered on the game connection.
        public async Task<T> AskAsync<T>(IPacket request, PacketDecoder<T> read) where T : class
        {
            await Messenger.SendAsync(request);
            return await Game.ReceiveAsync(read);
        }

        public async Task<PrGetUserRanking> PageAsync(uint page, uint pages = 3)
        {
            Assert.Equal(new PrRankingTotal(RankingKind.Characters, pages), await AskAsync(new PqGetUserRanking(page), PrRankingTotal.TryRead));
            return await Game.ReceiveAsync(PrGetUserRanking.TryRead);
        }

        public async Task<(PrGetUserRanking Page, byte Row)> FoundAsync(RankingSearchBy by, uint place = 0, string name = "", uint pages = 3)
        {
            Assert.Equal(new PrRankingTotal(RankingKind.Characters, pages), await AskAsync(new PqUserRankingSearch(by, place, name), PrRankingTotal.TryRead));
            var page = await Game.ReceiveAsync(PrGetUserRanking.TryRead);
            var found = await Game.ReceiveAsync(PrUserRankingSearch.TryRead);
            Assert.Equal(RankingSearchResult.Found, found.Result);
            return (page, found.Row);
        }

        public async Task EarnAsync(Character character, uint experience, MedalAwards medals = default) =>
            await Characters.KeepMatchAsync(new MatchRecord(Guid.NewGuid(), 1, 11, 3, null, 1, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch,
                [new MatchPayment(character.CharacterId, 0, MatchEnding.Played, true, experience, 0) { Medals = medals }]), TestContext.Current.CancellationToken);

        public async Task DeleteAsync(Character character) =>
            Assert.True(await Characters.DeleteAsync(character.AccountId, character.CharacterId, TestContext.Current.CancellationToken));

        // Nothing else was sent, on either connection.
        public async Task CheckQuietAsync()
        {
            await CheckMessengerQuietAsync(Messenger);
            await CheckGameConnectionQuietAsync(Game);
        }

        public async ValueTask DisposeAsync()
        {
            await Messenger.DisposeAsync();
            await Game.DisposeAsync();
            await Server.DisposeAsync();
        }
    }
}
