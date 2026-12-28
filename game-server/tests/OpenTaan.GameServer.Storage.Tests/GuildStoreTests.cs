using Microsoft.Extensions.Options;
using Npgsql;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Guilds;
using OpenTaan.GameServer.Inventories;
using OpenTaan.GameServer.Matches;
using OpenTaan.GameServer.SoulMates;
using OpenTaan.GameServer.Storage;
using OpenTaan.Protocol.Accounts;
using OpenTaan.Protocol.Characters;

namespace OpenTaan.Tests.Storage;

/// <summary>What a guild store must do, exercised against both, races between two players included.</summary>
public abstract class GuildStoreTests
{
    protected const string GuildName = "RồngVàng";
    protected const uint Cost = 2000;
    private const uint FirstAccount = 1001;

    private static readonly TimeSpan RejoinWait = TimeSpan.FromDays(3);

    protected static CancellationToken Cancel => TestContext.Current.CancellationToken;

    protected GuildClock Clock { get; } = new();

    protected abstract Task<Stores> NewStoresAsync(IOptions<GuildOptions> options);

    protected abstract Task GivenAccountsAsync(IEnumerable<uint> accountIds);

    /// <summary>The guilds as a server starting again would read them.</summary>
    protected abstract IGuildStore Reopen(Stores stores, IOptions<GuildOptions> options);

    [Fact]
    public async Task FoundingAGuildTakesItsCostAndMakesTheFounderItsMaster()
    {
        var (stores, options) = await StoresAsync();
        var kimi = Assert.Single(await PlayersAsync(stores, 1, gold: 2500));
        Assert.Null(await stores.Guilds.FindByMemberAsync(kimi.CharacterId, Cancel));

        var founding = await stores.Guilds.FoundAsync(kimi.CharacterId, GuildName, Cancel);

        Assert.Equal((GuildOutcome.Done, 500u), (founding.Outcome, founding.GoldLeft!.Value));
        Assert.Equal(500u, await GoldOfAsync(stores, kimi));
        var kept = (await Reopen(stores, options).FindByMemberAsync(kimi.CharacterId, Cancel))!;
        Assert.Equal((founding.Guild!.GuildId, GuildName, "", 0u, 1u), (kept.GuildId, kept.Name, kept.Notice, kept.Points, kept.Place));
        Assert.NotEqual(0u, kept.GuildId);
        var master = Assert.Single(kept.Members);
        Assert.Equal(new GuildMemberRecord(kimi.CharacterId, kimi.Name, 11, GuildGrade.Master, Clock.GetUtcNow()), master);
        Assert.Equal(master, Assert.Single(founding.Guild.Members));
        Assert.Equal(master, kept.Master);
    }

    [Fact]
    public async Task ARefusedFoundingTakesNoGoldAndLeavesNoGuild()
    {
        var (stores, _) = await StoresAsync();
        var founder = Assert.Single(await PlayersAsync(stores, 1, gold: Cost));
        var low = Assert.Single(await PlayersAsync(stores, 1, level: 10, gold: Cost, from: 1));
        var poor = Assert.Single(await PlayersAsync(stores, 1, gold: Cost - 1, from: 2));
        var rival = Assert.Single(await PlayersAsync(stores, 1, gold: 2 * Cost, from: 3));

        // Just enough of both is enough.
        Assert.Equal(GuildOutcome.Done, await FoundAsync(stores, founder, GuildName));
        Assert.Equal(0u, await GoldOfAsync(stores, founder));

        Assert.Equal(GuildOutcome.LevelTooLow, await FoundAsync(stores, low, "Khác"));
        Assert.Equal(GuildOutcome.NotEnoughGold, await FoundAsync(stores, poor, "Khác"));
        foreach (var name in (string[])["Sao", "Mười_chín_ký_tự_đây", "Hai chữ", "Sao!", "", null!])
        {
            Assert.Equal(GuildOutcome.InvalidName, await FoundAsync(stores, rival, name));
        }

        // Names that differ only in case are one name, in Vietnamese too.
        Assert.Equal(GuildOutcome.NameTaken, await FoundAsync(stores, rival, "rỒNGvàng"));
        Assert.Equal(GuildOutcome.NoSuchCharacter, (await stores.Guilds.FoundAsync(uint.MaxValue, "Khác", Cancel)).Outcome);
        Assert.Equal(2 * Cost, await GoldOfAsync(stores, rival));
        Assert.Equal((Cost, Cost - 1), (await GoldOfAsync(stores, low), await GoldOfAsync(stores, poor)));
        foreach (var refused in (Character[])[low, poor, rival])
        {
            Assert.Null(await stores.Guilds.FindByMemberAsync(refused.CharacterId, Cancel));
        }

        Assert.Equal(GuildOutcome.Done, await FoundAsync(stores, rival, "Tám_mươi_tám_ký_18"));
        Assert.Equal(GuildOutcome.InGuildAlready, await FoundAsync(stores, rival, "Khác"));
        Assert.Equal(Cost, await GoldOfAsync(stores, rival));
    }

    [Fact]
    public async Task OfPlayersFoundingUnderOneNameAtOnceOneSucceedsAndTheRestKeepTheirGold()
    {
        var (stores, _) = await StoresAsync();
        var players = await PlayersAsync(stores, 6, gold: Cost);

        var outcomes = await AtOnceAsync(players, player => FoundAsync(stores, player, player == players[0] ? GuildName : "RỒNGVÀNG"));

        Assert.Single(outcomes, outcome => outcome == GuildOutcome.Done);
        Assert.Equal(5, outcomes.Count(outcome => outcome == GuildOutcome.NameTaken));
        for (var index = 0; index < players.Length; index++)
        {
            Assert.Equal(outcomes[index] == GuildOutcome.Done ? 0u : Cost, await GoldOfAsync(stores, players[index]));
        }
    }

    [Fact]
    public async Task ACharacterFoundingTwoGuildsAtOnceFoundsOneAndPaysOnce()
    {
        var (stores, _) = await StoresAsync();
        var kimi = Assert.Single(await PlayersAsync(stores, 1, gold: 5 * Cost));

        var outcomes = await AtOnceAsync(["Bảo_Một", "Bảo_Hai", "Bảo_Ba"], name => FoundAsync(stores, kimi, name));

        Assert.Single(outcomes, outcome => outcome == GuildOutcome.Done);
        Assert.Equal(2, outcomes.Count(outcome => outcome == GuildOutcome.InGuildAlready));
        Assert.Equal(4 * Cost, await GoldOfAsync(stores, kimi));
    }

    [Fact]
    public async Task ACharacterJoinsOneGuildInTheLowestGradeAndIsListedAfterThoseBeforeIt()
    {
        var (stores, options) = await StoresAsync();
        var players = await PlayersAsync(stores, 4, gold: Cost);
        var guild = await FoundedAsync(stores, players[0], GuildName);
        var other = await FoundedAsync(stores, players[3], "Khác");

        Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(GuildOutcome.Done, await JoinAsync(stores, guild, players[2]));
        Clock.Advance(TimeSpan.FromMinutes(1));
        var joined = await stores.Guilds.JoinAsync(guild.GuildId, players[1].CharacterId, Cancel);

        Assert.Equal(GuildOutcome.Done, joined.Outcome);
        uint[] inOrder = [players[0].CharacterId, players[2].CharacterId, players[1].CharacterId];
        Assert.Equal(inOrder, joined.Guild!.Members.Select(member => member.CharacterId));
        Assert.Equal([GuildGrade.Master, GuildGrade.Member, GuildGrade.Member], joined.Guild.Members.Select(member => member.Grade));
        var reopened = (await Reopen(stores, options).FindByMemberAsync(players[1].CharacterId, Cancel))!;
        Assert.Equal(joined.Guild.Members, reopened.Members);

        Assert.Equal(GuildOutcome.InGuildAlready, await JoinAsync(stores, other, players[1]));
        Assert.Equal(GuildOutcome.InGuildAlready, await JoinAsync(stores, guild, players[1]));
        Assert.Equal(GuildOutcome.NoSuchGuild, (await stores.Guilds.JoinAsync(uint.MaxValue, players[1].CharacterId, Cancel)).Outcome);
        Assert.Equal(GuildOutcome.NoSuchCharacter, (await stores.Guilds.JoinAsync(guild.GuildId, uint.MaxValue, Cancel)).Outcome);
    }

    [Fact]
    public async Task OnlyAsManyJoinAtOnceAsThereArePlacesLeft()
    {
        var (stores, _) = await StoresAsync(options => options.MostMembers = 3);
        var players = await PlayersAsync(stores, 7, gold: Cost);
        var guild = await FoundedAsync(stores, players[0], GuildName);

        var outcomes = await AtOnceAsync(players[1..], player => JoinAsync(stores, guild, player));

        Assert.Equal(2, outcomes.Count(outcome => outcome == GuildOutcome.Done));
        Assert.Equal(4, outcomes.Count(outcome => outcome == GuildOutcome.Full));
        Assert.Equal(3, (await stores.Guilds.FindByMemberAsync(players[0].CharacterId, Cancel))!.Members.Count);
    }

    [Fact]
    public async Task ACharacterThatLeavesWaitsToJoinAgainAndOneExpelledDoesNot()
    {
        var (stores, options) = await StoresAsync();
        var players = await PlayersAsync(stores, 3, gold: Cost);
        var guild = await FoundedAsync(stores, players[0], GuildName, players[1], players[2]);

        var left = await stores.Guilds.LeaveAsync(players[1].CharacterId, Cancel);
        Assert.Equal(GuildOutcome.Done, left.Outcome);
        Assert.DoesNotContain(left.Guild!.Members, member => member.CharacterId == players[1].CharacterId);
        Assert.Null(await stores.Guilds.FindByMemberAsync(players[1].CharacterId, Cancel));
        Assert.Equal(GuildOutcome.NotInGuild, (await stores.Guilds.LeaveAsync(players[1].CharacterId, Cancel)).Outcome);

        Clock.Advance(RejoinWait - TimeSpan.FromSeconds(1));
        var reopened = stores with { Guilds = Reopen(stores, options) };
        Assert.Equal(GuildOutcome.LeftLately, await JoinAsync(reopened, guild, players[1]));
        Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(GuildOutcome.Done, await JoinAsync(reopened, guild, players[1]));

        // Leaving again starts the wait over.
        Assert.Equal(GuildOutcome.Done, (await stores.Guilds.LeaveAsync(players[1].CharacterId, Cancel)).Outcome);
        Assert.Equal(GuildOutcome.LeftLately, await JoinAsync(stores, guild, players[1]));

        Assert.Equal(GuildOutcome.Done, (await stores.Guilds.ExpelAsync(players[0].CharacterId, players[2].CharacterId, Cancel)).Outcome);
        Assert.Null(await stores.Guilds.FindByMemberAsync(players[2].CharacterId, Cancel));
        Assert.Equal(GuildOutcome.Done, await JoinAsync(stores, guild, players[2]));

        // One that left may found a guild of its own at once.
        Assert.Equal(GuildOutcome.Done, await FoundAsync(stores, players[1], "Khác"));
    }

    [Fact]
    public async Task WithNoWaitSetACharacterThatLeftJoinsAgainAtOnce()
    {
        var (stores, _) = await StoresAsync(options => options.RejoinWait = TimeSpan.Zero);
        var players = await PlayersAsync(stores, 2, gold: Cost);
        var guild = await FoundedAsync(stores, players[0], GuildName, players[1]);

        Assert.Equal(GuildOutcome.Done, (await stores.Guilds.LeaveAsync(players[1].CharacterId, Cancel)).Outcome);
        Assert.Equal(GuildOutcome.Done, await JoinAsync(stores, guild, players[1]));
    }

    [Fact]
    public async Task TheMasterLeavesOnlyLastAndTheGuildClosesFreeingItsName()
    {
        var (stores, _) = await StoresAsync();
        var players = await PlayersAsync(stores, 3, gold: Cost);
        var guild = await FoundedAsync(stores, players[0], GuildName, players[1]);

        Assert.Equal(new GuildChange(GuildOutcome.MustHandOver), await stores.Guilds.LeaveAsync(players[0].CharacterId, Cancel));
        Assert.Equal(GuildOutcome.Done, (await stores.Guilds.LeaveAsync(players[1].CharacterId, Cancel)).Outcome);
        Assert.Equal(new GuildChange(GuildOutcome.Closed), await stores.Guilds.LeaveAsync(players[0].CharacterId, Cancel));

        Assert.Null(await stores.Guilds.FindByMemberAsync(players[0].CharacterId, Cancel));
        Assert.Equal(GuildOutcome.NoSuchGuild, await JoinAsync(stores, guild, players[2]));
        var again = await FoundedAsync(stores, players[2], GuildName);
        Assert.NotEqual(guild.GuildId, again.GuildId);
        Assert.Equal(GuildOutcome.LeftLately, await JoinAsync(stores, again, players[0]));
    }

    [Fact]
    public async Task AMemberIsExpelledOnlyByAHigherGradeWithTheRight()
    {
        var (stores, _) = await StoresAsync();
        var players = await PlayersAsync(stores, 6, gold: Cost);
        var (master, officer, second, member, last, outsider) = (players[0], players[1], players[2], players[3], players[4], players[5]);
        await FoundedAsync(stores, master, GuildName, officer, second, member, last);
        await FoundedAsync(stores, outsider, "Khác");
        await PromoteAsync(stores, master, officer);
        await PromoteAsync(stores, master, second);

        Assert.Equal(GuildOutcome.NotAllowed, await ExpelAsync(stores, member, last));
        Assert.Equal(GuildOutcome.NotAllowed, await ExpelAsync(stores, officer, second));
        Assert.Equal(GuildOutcome.NotAllowed, await ExpelAsync(stores, officer, officer));
        Assert.Equal(GuildOutcome.IsMaster, await ExpelAsync(stores, officer, master));
        Assert.Equal(GuildOutcome.IsMaster, await ExpelAsync(stores, master, master));
        Assert.Equal(GuildOutcome.NoSuchMember, await ExpelAsync(stores, officer, outsider));
        Assert.Equal(5, (await stores.Guilds.FindByMemberAsync(master.CharacterId, Cancel))!.Members.Count);

        Assert.Equal(GuildOutcome.Done, await ExpelAsync(stores, officer, member));
        Assert.Equal(GuildOutcome.Done, await ExpelAsync(stores, master, second));
        Assert.Equal(GuildOutcome.NotInGuild, await ExpelAsync(stores, second, last));
        Assert.Equal([master.CharacterId, officer.CharacterId, last.CharacterId],
            (await stores.Guilds.FindByMemberAsync(last.CharacterId, Cancel))!.Members.Select(kept => kept.CharacterId));
    }

    [Fact]
    public async Task OnlyTheMasterChangesGradesAndNeverToItsOwn()
    {
        var (stores, options) = await StoresAsync();
        var players = await PlayersAsync(stores, 4, gold: Cost);
        var (master, officer, member, outsider) = (players[0], players[1], players[2], players[3]);
        await FoundedAsync(stores, master, GuildName, officer, member);

        var promoted = await stores.Guilds.ChangeGradeAsync(master.CharacterId, officer.CharacterId, promote: true, Cancel);
        Assert.Equal(GuildOutcome.Done, promoted.Outcome);
        Assert.Equal(GuildGrade.Officer, promoted.Guild!.Find(officer.CharacterId)!.Grade);

        Assert.Equal(GuildOutcome.OnlyMasterIsHigher, await GradeAsync(stores, master, officer, promote: true));
        Assert.Equal(GuildOutcome.OnlyMasterIsHigher, await GradeAsync(stores, master, master, promote: true));
        Assert.Equal(GuildOutcome.NotAllowed, await GradeAsync(stores, master, master, promote: false));
        Assert.Equal(GuildOutcome.LowestGrade, await GradeAsync(stores, master, member, promote: false));
        Assert.Equal(GuildOutcome.NotAllowed, await GradeAsync(stores, officer, member, promote: true));
        Assert.Equal(GuildOutcome.NoSuchMember, await GradeAsync(stores, master, outsider, promote: true));
        Assert.Equal(GuildOutcome.NotInGuild, await GradeAsync(stores, outsider, member, promote: true));
        Assert.Equal([GuildGrade.Master, GuildGrade.Officer, GuildGrade.Member],
            (await Reopen(stores, options).FindByMemberAsync(member.CharacterId, Cancel))!.Members.Select(kept => kept.Grade));

        Assert.Equal(GuildOutcome.Done, await GradeAsync(stores, master, officer, promote: false));
        Assert.Equal(GuildGrade.Member, (await Reopen(stores, options).FindByMemberAsync(member.CharacterId, Cancel))!.Find(officer.CharacterId)!.Grade);
    }

    [Fact]
    public async Task HandingAGuildOverMakesTheOldMasterAnOfficerWhoMayThenLeave()
    {
        var (stores, options) = await StoresAsync();
        var players = await PlayersAsync(stores, 4, gold: Cost);
        var (master, officer, heir, outsider) = (players[0], players[1], players[2], players[3]);
        await FoundedAsync(stores, master, GuildName, officer, heir);
        await PromoteAsync(stores, master, officer);

        Assert.Equal(GuildOutcome.NotAllowed, await HandOverAsync(stores, officer, heir));
        Assert.Equal(GuildOutcome.IsMaster, await HandOverAsync(stores, master, master));
        Assert.Equal(GuildOutcome.NoSuchMember, await HandOverAsync(stores, master, outsider));
        Assert.Equal(GuildOutcome.NotInGuild, await HandOverAsync(stores, outsider, heir));

        var handed = await stores.Guilds.HandOverAsync(master.CharacterId, heir.CharacterId, Cancel);
        Assert.Equal(GuildOutcome.Done, handed.Outcome);
        GuildGrade[] grades = [GuildGrade.Officer, GuildGrade.Officer, GuildGrade.Master];
        Assert.Equal(grades, handed.Guild!.Members.Select(member => member.Grade));
        Assert.Equal(grades, (await Reopen(stores, options).FindByMemberAsync(heir.CharacterId, Cancel))!.Members.Select(member => member.Grade));

        Assert.Equal(GuildOutcome.NotAllowed, await HandOverAsync(stores, master, officer));
        Assert.Equal(GuildOutcome.Done, (await stores.Guilds.LeaveAsync(master.CharacterId, Cancel)).Outcome);

        // An officer handed the guild is only its master, and hands it on as one.
        Assert.Equal(GuildOutcome.Done, await HandOverAsync(stores, heir, officer));
        Assert.Equal([GuildGrade.Master, GuildGrade.Officer],
            (await Reopen(stores, options).FindByMemberAsync(heir.CharacterId, Cancel))!.Members.Select(member => member.Grade));
    }

    [Fact]
    public async Task TheNoticeIsKeptUpToWhatTheClientsBoxHolds()
    {
        var (stores, options) = await StoresAsync();
        var players = await PlayersAsync(stores, 4, gold: Cost);
        var (master, officer, member, outsider) = (players[0], players[1], players[2], players[3]);
        await FoundedAsync(stores, master, GuildName, officer, member);
        await PromoteAsync(stores, master, officer);
        var longest = new string('ồ', Guild.LongestNotice);

        var changed = await stores.Guilds.SetNoticeAsync(officer.CharacterId, longest, Cancel);
        Assert.Equal((GuildOutcome.Done, longest), (changed.Outcome, changed.Guild!.Notice));
        Assert.Equal(GuildOutcome.InvalidNotice, await NoticeAsync(stores, master, longest + "ồ"));
        Assert.Equal(GuildOutcome.InvalidNotice, await NoticeAsync(stores, master, "Chào\0"));
        Assert.Equal(GuildOutcome.NotAllowed, await NoticeAsync(stores, member, "Chào"));
        Assert.Equal(GuildOutcome.NotInGuild, await NoticeAsync(stores, outsider, "Chào"));
        Assert.Equal(longest, (await Reopen(stores, options).FindByMemberAsync(member.CharacterId, Cancel))!.Notice);

        Assert.Equal(GuildOutcome.Done, await NoticeAsync(stores, master, ""));
        Assert.Equal("", (await Reopen(stores, options).FindByMemberAsync(member.CharacterId, Cancel))!.Notice);
    }

    [Fact]
    public async Task ACharacterInAGuildIsNotDeletedUntilItLeaves()
    {
        var (stores, options) = await StoresAsync();
        var players = await PlayersAsync(stores, 2, gold: Cost);
        var (master, member) = (players[0], players[1]);
        await FoundedAsync(stores, master, GuildName, member);

        Assert.Equal(CharacterDeletion.InGuild, await DeleteAsync(stores, member));
        Assert.Equal(CharacterDeletion.InGuild, await DeleteAsync(stores, master));
        Assert.Equal(CharacterDeletion.NotOwned, await stores.Characters.DeleteWithStatusAsync(master.AccountId, member.CharacterId, Cancel));

        Assert.Equal(SoulMateOutcome.Invited, (await stores.SoulMates.InviteAsync(master.CharacterId, member.Name, _ => true, Cancel)).Outcome);
        Assert.Equal(SoulMateOutcome.Accepted,
            (await stores.SoulMates.AnswerAsync(member.CharacterId, master.CharacterId, true, _ => true, Cancel)).Outcome);
        Assert.Equal(CharacterDeletion.InGuildAndHasSoulMate, await DeleteAsync(stores, member));

        Assert.Equal(GuildOutcome.Done, (await stores.Guilds.LeaveAsync(member.CharacterId, Cancel)).Outcome);
        Assert.Equal(CharacterDeletion.HasSoulMate, await DeleteAsync(stores, member));
        Assert.Equal(SoulMateOutcome.Deleted, (await stores.SoulMates.DeleteAsync(member.CharacterId, master.CharacterId, Cancel)).Outcome);
        Assert.Equal(CharacterDeletion.Deleted, await DeleteAsync(stores, member));
        Assert.Equal([master.CharacterId],
            (await Reopen(stores, options).FindByMemberAsync(master.CharacterId, Cancel))!.Members.Select(kept => kept.CharacterId));
    }

    [Fact]
    public async Task ACharacterDeletedAsItJoinsEitherJoinsOrIsGoneNeverBoth()
    {
        var (stores, _) = await StoresAsync();
        var players = await PlayersAsync(stores, 9, gold: Cost);
        var guild = await FoundedAsync(stores, players[0], GuildName);

        await AtOnceAsync(players[1..].SelectMany(player => (Func<Task>[])
        [
            () => JoinAsync(stores, guild, player),
            () => DeleteAsync(stores, player),
        ]).ToArray(), async act =>
        {
            await act();
            return true;
        });

        var members = (await stores.Guilds.FindByMemberAsync(players[0].CharacterId, Cancel))!.Members.Select(member => member.CharacterId).ToHashSet();
        foreach (var player in players[1..])
        {
            Assert.Equal(members.Contains(player.CharacterId), await stores.Characters.FindByIdAsync(player.CharacterId, Cancel) is not null);
        }
    }

    [Fact]
    public async Task AMasterHandingOverToAMemberWhoLeavesAtOnceLeavesTheGuildOneMaster()
    {
        var (stores, _) = await StoresAsync();
        var players = await PlayersAsync(stores, 3, gold: Cost);
        var (master, heir, member) = (players[0], players[1], players[2]);
        await FoundedAsync(stores, master, GuildName, heir, member);

        var outcomes = await AtOnceAsync((Func<Task<GuildOutcome>>[])
        [
            () => HandOverAsync(stores, master, heir),
            async () => (await stores.Guilds.LeaveAsync(heir.CharacterId, Cancel)).Outcome,
        ], act => act());

        // Whichever came first, the other was refused for it.
        Assert.True(outcomes is [GuildOutcome.Done, GuildOutcome.MustHandOver] or [GuildOutcome.NoSuchMember, GuildOutcome.Done],
            string.Join(", ", outcomes));
        var guild = (await stores.Guilds.FindByMemberAsync(member.CharacterId, Cancel))!;
        Assert.Equal(outcomes[0] == GuildOutcome.Done ? heir.CharacterId : master.CharacterId, guild.Master.CharacterId);
    }

    [Fact]
    public async Task MembersAreShownWithTheLevelTheyHaveNow()
    {
        var (stores, _) = await StoresAsync();
        var master = Assert.Single(await PlayersAsync(stores, 1, gold: Cost));
        var member = Assert.Single(await PlayersAsync(stores, 1, level: 1, from: 1));
        await FoundedAsync(stores, master, GuildName, member);

        var match = new MatchRecord(Guid.NewGuid(), 1, 11, 3, null, 1, Clock.GetUtcNow(), Clock.GetUtcNow(),
            [new MatchPayment(member.CharacterId, 0, MatchEnding.Played, true, LevelTable.FirstLevelCost, 0)]);
        var paid = await stores.Characters.KeepMatchAsync(match, Cancel);

        Assert.Equal(2, paid[member.CharacterId].Level);
        Assert.Equal(2, (await stores.Guilds.FindByMemberAsync(master.CharacterId, Cancel))!.Find(member.CharacterId)!.Level);
    }

    [Fact]
    public async Task OfGuildsWithAsManyPointsTheOlderComesFirstAndTheRestMoveUpAsOneCloses()
    {
        var (stores, options) = await StoresAsync();
        var players = await PlayersAsync(stores, 3, gold: Cost);
        await FoundedAsync(stores, players[0], "Bảo_Một");
        await FoundedAsync(stores, players[1], "Bảo_Hai");
        var last = await stores.Guilds.FoundAsync(players[2].CharacterId, "Bảo_Ba", Cancel);

        Assert.Equal(3u, last.Guild!.Place);
        Assert.Equal((uint[])[1, 2, 3], await PlacesAsync(stores.Guilds, players));

        await stores.Guilds.LeaveAsync(players[0].CharacterId, Cancel);
        Assert.Equal((uint[])[1, 2], await PlacesAsync(Reopen(stores, options), players[1..]));
    }

    [Fact]
    public async Task ACharacterCarriesTheNameOfTheGuildItIsIn()
    {
        var (stores, _) = await StoresAsync();
        var players = await PlayersAsync(stores, 2, gold: Cost);
        Assert.Equal(("", ""), await NamesAsync(players[1]));

        await FoundedAsync(stores, players[0], GuildName, players[1]);
        Assert.Equal((GuildName, GuildName), await NamesAsync(players[0]));
        Assert.Equal((GuildName, GuildName), await NamesAsync(players[1]));

        await stores.Guilds.LeaveAsync(players[1].CharacterId, Cancel);
        Assert.Equal(("", ""), await NamesAsync(players[1]));

        async Task<(string ById, string ByAccount)> NamesAsync(Character player) => (
            (await stores.Characters.FindByIdAsync(player.CharacterId, Cancel))!.Info.GuildName,
            Assert.Single(await stores.Characters.FindByAccountAsync(player.AccountId, Cancel)).Info.GuildName);
    }

    [Fact]
    public async Task AMatchAddsWhatItsCharactersEarnedToTheGuildsTheyAreInOnce()
    {
        var (stores, options) = await StoresAsync();
        var players = await PlayersAsync(stores, 5, gold: Cost);
        var first = await FoundedAsync(stores, players[0], "Bảo_Một", players[1], players[4]);
        var second = await FoundedAsync(stores, players[2], "Bảo_Hai");
        var match = MatchEarning((players[2], 20), (players[0], 12), (players[1], 5), (players[3], 10), (players[4], 0));

        // Kept again, as after an answer that was lost, it tells the same and adds nothing.
        for (var time = 0; time < 2; time++)
        {
            var paid = await stores.Characters.KeepMatchAsync(match, Cancel);
            Assert.Equal((uint?[])[12, 5, 20, null, null], players.Select(player => paid[player.CharacterId].GuildPoints));
            var standings = await Reopen(stores, options).StandingsAsync([first.GuildId, second.GuildId, 999_999], Cancel);
            Assert.Equal([(first.GuildId, new GuildStanding(2, 17)), (second.GuildId, new GuildStanding(1, 20))],
                standings.Select(standing => (standing.Key, standing.Value)).OrderBy(standing => standing.Key));
        }

        // What a character earns later is its guild's of then.
        await stores.Guilds.LeaveAsync(players[1].CharacterId, Cancel);
        var later = await stores.Characters.KeepMatchAsync(MatchEarning((players[1], 5), (players[4], 7)), Cancel);
        Assert.Equal((null, 7u), (later[players[1].CharacterId].GuildPoints, later[players[4].CharacterId].GuildPoints));
        var kept = (await stores.Guilds.FindByMemberAsync(players[0].CharacterId, Cancel))!;
        Assert.Equal((1u, 24u), (kept.Place, kept.Points));
    }

    [Fact]
    public async Task AGuildsPointsStopAtTheMostTheClientCanBeSent()
    {
        var (stores, _) = await StoresAsync();
        var master = Assert.Single(await PlayersAsync(stores, 1, gold: Cost));
        var guild = await FoundedAsync(stores, master, GuildName);

        await stores.Characters.KeepMatchAsync(MatchEarning((master, uint.MaxValue - 1)), Cancel);
        await stores.Characters.KeepMatchAsync(MatchEarning((master, 5)), Cancel);

        Assert.Equal(new GuildStanding(1, uint.MaxValue), (await stores.Guilds.StandingsAsync([guild.GuildId], Cancel))[guild.GuildId]);
    }

    [Fact]
    public async Task MatchesKeptAtOnceWithChangesToTheirGuildsAddEveryPoint()
    {
        const int Matches = 24;
        var (stores, _) = await StoresAsync();
        var players = await PlayersAsync(stores, 4, gold: Cost);
        var first = await FoundedAsync(stores, players[0], "Bảo_Một", players[1]);
        var second = await FoundedAsync(stores, players[2], "Bảo_Hai", players[3]);

        await AtOnceAsync([.. Enumerable.Range(0, Matches)], async number =>
        {
            // Each match names the characters, and so the guilds, in another order.
            var order = players.Skip(number % 4).Concat(players.Take(number % 4)).Select(player => (player, 3u)).ToArray();
            await stores.Characters.KeepMatchAsync(MatchEarning(order), Cancel);
            var master = players[number % 2 * 2];
            var notice = await stores.Guilds.SetNoticeAsync(master.CharacterId, $"Tin {number}", Cancel);
            var grade = await stores.Guilds.ChangeGradeAsync(master.CharacterId, players[(number % 2 * 2) + 1].CharacterId, number % 4 < 2, Cancel);
            Assert.Equal(GuildOutcome.Done, notice.Outcome);
            return grade.Outcome;
        });

        var standings = await stores.Guilds.StandingsAsync([first.GuildId, second.GuildId], Cancel);
        Assert.Equal((new GuildStanding(1, Matches * 6), new GuildStanding(2, Matches * 6)), (standings[first.GuildId], standings[second.GuildId]));
    }

    // A match that pays its characters nothing but what each earns its guild.
    private MatchRecord MatchEarning(params (Character Character, uint Points)[] earned) =>
        new(Guid.NewGuid(), 1, 11, 3, null, 1, Clock.GetUtcNow(), Clock.GetUtcNow(),
        [
            .. earned.Select((each, slot) => new MatchPayment(each.Character.CharacterId, (byte)slot, MatchEnding.Played, true, 0, 0)
            {
                GuildPoints = each.Points,
            }),
        ]);

    protected static async Task<uint[]> PlacesAsync(IGuildStore guilds, IEnumerable<Character> players)
    {
        var places = new List<uint>();
        foreach (var player in players)
        {
            places.Add((await guilds.FindByMemberAsync(player.CharacterId, Cancel))!.Place);
        }

        return [.. places];
    }

    protected static GuildOptions Settings() => new()
    {
        MinimumLevel = 11,
        FoundingCost = Cost,
        MostMembers = 50,
        RejoinWait = RejoinWait,
        GroupNames = Enum.GetValues<GuildGrade>().ToDictionary(grade => grade, grade => grade.ToString()),
    };

    protected async Task<(Stores Stores, IOptions<GuildOptions> Options)> StoresAsync(Action<GuildOptions>? change = null)
    {
        var settings = Settings();
        change?.Invoke(settings);
        var options = Options.Create(settings);
        return (await NewStoresAsync(options), options);
    }

    // Characters named Player0 on, from the account at an offset, of a level and with gold.
    protected async Task<Character[]> PlayersAsync(Stores stores, int count, ushort level = 11, uint gold = 0, int from = 0)
    {
        var accounts = Enumerable.Range(from, count).Select(offset => FirstAccount + (uint)offset).ToArray();
        await GivenAccountsAsync(accounts);
        var bar = LevelTable.BarAt(level)!.Value;
        var players = new List<Character>();
        foreach (var account in accounts)
        {
            var name = $"Player{account}";
            var created = await stores.Characters.CreateAsync(account, name, id => new Character(
                account,
                new CharacterInfo(id, name, level, bar.Floor, bar.Floor, bar.Ceiling, gold, Gender.Male, 0, 0, 0, 0, 0, 0, 0, 0, 0, string.Empty),
                Character.AppearanceOf(Gender.Male, id, level, new AppearanceSlot[AppearanceSlot.Count])), Cancel);
            Assert.Equal(CharacterCreationOutcome.Created, created.Outcome);
            players.Add(created.Character!);
        }

        return [.. players];
    }

    protected static async Task<Guild> FoundedAsync(Stores stores, Character founder, string name, params Character[] members)
    {
        var founding = await stores.Guilds.FoundAsync(founder.CharacterId, name, Cancel);
        Assert.Equal(GuildOutcome.Done, founding.Outcome);
        foreach (var member in members)
        {
            Assert.Equal(GuildOutcome.Done, await JoinAsync(stores, founding.Guild!, member));
        }

        return founding.Guild!;
    }

    private static async Task<uint> GoldOfAsync(Stores stores, Character character) =>
        (await stores.Characters.FindByIdAsync(character.CharacterId, Cancel))!.Info.Gold;

    private static async Task<GuildOutcome> FoundAsync(Stores stores, Character founder, string name) =>
        (await stores.Guilds.FoundAsync(founder.CharacterId, name, Cancel)).Outcome;

    private static async Task<GuildOutcome> JoinAsync(Stores stores, Guild guild, Character joining) =>
        (await stores.Guilds.JoinAsync(guild.GuildId, joining.CharacterId, Cancel)).Outcome;

    private static async Task<GuildOutcome> ExpelAsync(Stores stores, Character actor, Character target) =>
        (await stores.Guilds.ExpelAsync(actor.CharacterId, target.CharacterId, Cancel)).Outcome;

    private static async Task<GuildOutcome> GradeAsync(Stores stores, Character actor, Character target, bool promote) =>
        (await stores.Guilds.ChangeGradeAsync(actor.CharacterId, target.CharacterId, promote, Cancel)).Outcome;

    private static async Task PromoteAsync(Stores stores, Character master, Character member) =>
        Assert.Equal(GuildOutcome.Done, await GradeAsync(stores, master, member, promote: true));

    private static async Task<GuildOutcome> HandOverAsync(Stores stores, Character actor, Character target) =>
        (await stores.Guilds.HandOverAsync(actor.CharacterId, target.CharacterId, Cancel)).Outcome;

    private static async Task<GuildOutcome> NoticeAsync(Stores stores, Character actor, string notice) =>
        (await stores.Guilds.SetNoticeAsync(actor.CharacterId, notice, Cancel)).Outcome;

    private static async Task<CharacterDeletion> DeleteAsync(Stores stores, Character character) =>
        await stores.Characters.DeleteWithStatusAsync(character.AccountId, character.CharacterId, Cancel);

    // Does the same for each, all of them released together.
    private static async Task<TResult[]> AtOnceAsync<T, TResult>(IReadOnlyCollection<T> each, Func<T, Task<TResult>> act)
    {
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var acting = each.Select(async one =>
        {
            await start.Task;
            return await act(one);
        }).ToArray();
        start.SetResult();
        return await Task.WhenAll(acting);
    }

    protected sealed record Stores(ICharacterStore Characters, IGuildStore Guilds, ISoulMateStore SoulMates);

    protected sealed class GuildClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 1, 15, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan elapsed) => _now += elapsed;
    }
}

public sealed class InMemoryGuildStoreTests : GuildStoreTests
{
    protected override Task<Stores> NewStoresAsync(IOptions<GuildOptions> options)
    {
        var characters = new InMemoryCharacterStore();
        return Task.FromResult(new Stores(characters, new InMemoryGuildStore(characters, options, Clock), new InMemorySoulMateStore(characters, Clock)));
    }

    protected override Task GivenAccountsAsync(IEnumerable<uint> accountIds) => Task.CompletedTask;

    protected override IGuildStore Reopen(Stores stores, IOptions<GuildOptions> options) => stores.Guilds;
}

[Collection(nameof(PostgresServer))]
public sealed class PostgresGuildStoreTests(PostgresServer server) : GuildStoreTests, IAsyncDisposable
{
    private TestDatabase? _database;

    [Fact]
    public async Task TheDatabaseItselfKeepsEachGuildOneMasterWhoIsItsMember()
    {
        var (stores, _) = await StoresAsync();
        var players = await PlayersAsync(stores, 3, gold: Cost);
        var guild = await FoundedAsync(stores, players[0], GuildName, players[1]);

        await RefusedAsync(PostgresErrorCodes.ForeignKeyViolation, $"DELETE FROM guild_members WHERE character_id = {players[0].CharacterId}");
        await RefusedAsync(PostgresErrorCodes.ForeignKeyViolation,
            $"UPDATE guilds SET master_character_id = {players[2].CharacterId} WHERE guild_id = {guild.GuildId}");
        await RefusedAsync(PostgresErrorCodes.ForeignKeyViolation,
            $"INSERT INTO guilds (name, name_key, master_character_id, founded_at) VALUES ('Khác', 'KHÁC', {players[2].CharacterId}, now())");
        await RefusedAsync(PostgresErrorCodes.UniqueViolation,
            $"INSERT INTO guild_members (character_id, guild_id, joined_at) VALUES ({players[1].CharacterId}, {guild.GuildId}, now())");
        await RefusedAsync(PostgresErrorCodes.RestrictViolation, $"DELETE FROM characters WHERE character_id = {players[1].CharacterId}");

        Assert.Equal(2, (await stores.Guilds.FindByMemberAsync(players[0].CharacterId, Cancel))!.Members.Count);
    }

    [Fact]
    public async Task MorePointsComeFirstWhateverTheAge()
    {
        var (stores, _) = await StoresAsync();
        var players = await PlayersAsync(stores, 3, gold: Cost);
        await FoundedAsync(stores, players[0], "Bảo_Một");
        await FoundedAsync(stores, players[1], "Bảo_Hai");
        await FoundedAsync(stores, players[2], "Bảo_Ba");

        await _database!.ExecuteAsync("UPDATE guilds SET points = CASE name WHEN 'Bảo_Một' THEN 5 ELSE 20 END", Cancel);

        Assert.Equal((uint[])[3, 1, 2], await PlacesAsync(stores.Guilds, players));
        Assert.Equal(20u, (await stores.Guilds.FindByMemberAsync(players[1].CharacterId, Cancel))!.Points);
    }

    protected override async Task<Stores> NewStoresAsync(IOptions<GuildOptions> options)
    {
        _database = await server.NewDatabaseAsync(Cancel);
        var source = _database.Open();
        var characters = new PostgresCharacterStore(source, ItemTable.None);
        return new Stores(characters, new PostgresGuildStore(source, options, Clock), new PostgresSoulMateStore(source, characters, Clock));
    }

    protected override async Task GivenAccountsAsync(IEnumerable<uint> accountIds)
    {
        foreach (var accountId in accountIds)
        {
            await _database!.ExecuteAsync(
                "INSERT INTO accounts (account_id, player_id, email, hashed_password, gender) " +
                $"VALUES ({accountId}, {accountId}, 'guild{accountId}@example.test', 'x', 1)", Cancel);
        }
    }

    protected override IGuildStore Reopen(Stores stores, IOptions<GuildOptions> options) => new PostgresGuildStore(_database!.Open(), options, Clock);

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
