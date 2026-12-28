using System.Buffers;
using OpenTaan.GameServer.Friends;
using OpenTaan.GameServer.Guilds;
using OpenTaan.GameServer.Matches;
using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol;
using OpenTaan.Protocol.Chat;
using OpenTaan.Protocol.GamePlay;
using OpenTaan.Protocol.Guilds;
using OpenTaan.Protocol.Lobby;
using OpenTaan.Protocol.Rooms;
using static OpenTaan.Tests.GameServer.Matching;
using static OpenTaan.Tests.GameServer.Playing;

namespace OpenTaan.Tests.GameServer;

/// <summary>Inviting, leaving, expelling, grades, handing over and notices: every request here goes through the messenger's own routes.</summary>
public sealed partial class GuildFlowTests
{
    [Fact]
    public async Task AnInvitedPlayerWhoAcceptsJoinsAndEveryoneSeesIt()
    {
        var (services, _, guilds) = Services();
        await using var kimi = await ArriveAsync(services, ChannelId, "Kimi");
        await using var hanh = await ArriveAsync(services, ChannelId, "Hanh");
        await using var rong = await InLobbyAsync(services, OtherChannelId, "Rồng");
        await using var watcher = await InLobbyAsync(services, OtherChannelId, "Linh");
        var guildId = await ShownAsync(services, guilds, kimi, hanh);
        await guilds.ChangeGradeAsync(IdOf(kimi), IdOf(hanh), promote: true, Cancel);

        await AskAsync(services, kimi, new PqInvitingGuild("rồng", guildId));
        Assert.Equal(["invite Invited"], await ToldAsync(kimi));
        Assert.Equal(["asked RồngVàng by Kimi"], await ToldAsync(rong));

        // Another member's invitation meanwhile asks nothing more, and is answered with the first.
        await AskAsync(services, hanh, new PqInvitingGuild("Rồng", guildId));
        Assert.Equal(["invite Invited"], await ToldAsync(hanh));
        Assert.Empty(await ToldAsync(rong));
        await UntilQuietAsync(watcher);

        await AskAsync(services, rong, new PaInvitingGuild(guildId, true));

        Assert.Equal(["guild Kimi:3 Hanh:2 Rồng:1", "rank 1", "online Lobby Lobby Lobby", "told YouJoined"], await ToldAsync(rong));
        foreach (var member in (Player[])[kimi, hanh])
        {
            Assert.Equal(["guild Kimi:3 Hanh:2 Rồng:1", "online Lobby Lobby Lobby", "told Accepted"], await ToldAsync(member));
        }

        Assert.Equal([(IdOf(rong), GuildName)], await NamesSeenAsync(watcher));
        Assert.Equal(3, (await guilds.FindByMemberAsync(IdOf(rong), Cancel))!.Members.Count);
    }

    [Fact]
    public async Task ARefusalIsToldToWhoeverInvitedAloneAndThePlayerCanBeInvitedAgain()
    {
        var (services, _, guilds) = Services();
        await using var kimi = await ArriveAsync(services, ChannelId, "Kimi");
        await using var rong = await InLobbyAsync(services, OtherChannelId, "Rồng");
        var guildId = await ShownAsync(services, guilds, kimi);
        await AskAsync(services, kimi, new PqInvitingGuild("Rồng", guildId));
        await ToldAsync(kimi, rong);

        await AskAsync(services, rong, new PaInvitingGuild(guildId, false));
        Assert.Equal(["told Refused"], await ToldAsync(kimi));
        Assert.Empty(await ToldAsync(rong));

        // Answered already: refusing again says nothing, and accepting is told it is too late.
        await AskAsync(services, rong, new PaInvitingGuild(guildId, false));
        Assert.Empty(await ToldAsync(kimi, rong));
        await AskAsync(services, rong, new PaInvitingGuild(guildId, true));
        Assert.Equal(["told YouCannotJoin"], await ToldAsync(kimi, rong));

        await AskAsync(services, kimi, new PqInvitingGuild("Rồng", guildId));
        Assert.Equal(["invite Invited", "asked RồngVàng by Kimi"], await ToldAsync(kimi, rong));
    }

    [Fact]
    public async Task WhoCannotInviteOrBeInvitedIsAnsweredWithTheReason()
    {
        var (services, _, guilds) = Services();
        await using var kimi = await ArriveAsync(services, ChannelId, "Kimi");
        await using var hanh = await ArriveAsync(services, ChannelId, "Hanh");
        await using var other = await InLobbyAsync(services, OtherChannelId, "Hoang");
        await using var two = await InLobbyAsync(services, OtherChannelId, "Linh", "Rồng");
        var guildId = await ShownAsync(services, guilds, kimi, hanh);
        await guilds.FoundAsync(IdOf(other), "Khác", Cancel);

        foreach (var (asker, name, guild, expected) in ((Player, string, uint, string)[])
                 [
                     (hanh, "Linh", guildId, "Failed"),
                     (two, "Hoang", guildId, "Failed"),
                     (kimi, "Linh", guildId + 1, "Failed"),
                     (kimi, "Vắng", guildId, "NotOnline"),
                     (kimi, "Hoang", guildId, "InAnotherGuild"),
                     (kimi, "Hanh", guildId, "Failed"),
                     (kimi, "Kimi", guildId, "Failed"),
                     (kimi, "Rồng", guildId, "Failed"),
                 ])
        {
            await AskAsync(services, asker, new PqInvitingGuild(name, guild));
            Assert.Equal([$"invite {expected}"], await ToldAsync(kimi, hanh, other, two));
        }
    }

    [Fact]
    public async Task InvitationsAreAskedOneAtATimeAgainOnEachNewScreenAndNeverDuringAMatch()
    {
        var time = new ManualTime();
        var (services, _, guilds) = Services(time: time);
        await using var kimi = await ArriveAsync(services, OtherChannelId, "Kimi");
        await using var hoang = await ArriveAsync(services, OtherChannelId, "Hoang");
        await using var rong = await ArriveAsync(services, ChannelId, "Rồng");
        await using var guest = await ArriveAsync(services, ChannelId, "Linh");
        var first = await ShownAsync(services, guilds, kimi);
        var second = (await guilds.FoundAsync(IdOf(hoang), "Khác", Cancel)).Guild!.GuildId;
        await EnterAnyLobbyAsync(hoang);

        await TeamRoomAsync(rong, guest);
        await StartedAsync(rong, rong, guest);
        await AskAsync(services, kimi, new PqInvitingGuild("Rồng", first));
        await AskAsync(services, hoang, new PqInvitingGuild("Rồng", second));
        await guest.SendAsync(new PcGamePlayGiveUp());
        await UntilQuietAsync(guest);
        Assert.Empty(await ToldAsync(rong));

        // Back in its room, it is asked about the first alone, and about that again in the lobby.
        time.Advance(SessionHarness.ShippedMatchOptions().ResultWait);
        Assert.Equal(["asked RồngVàng by Kimi"], await ToldAsync(rong));
        await rong.SendAsync(new PqGameSessionLeave(RoomNumber: 0, Reason: 0));
        Assert.Empty(await ToldAsync(rong));
        for (var entry = 0; entry < 2; entry++)
        {
            await rong.SendAsync(LobbyEntry);
            Assert.Equal(entry == 0 ? ["forget", "asked RồngVàng by Kimi"] : ["asked RồngVàng by Kimi"], await ToldAsync(rong));
        }

        // Its answer brings the next, and joining ends whatever is left.
        await UntilQuietAsync(kimi);
        await AskAsync(services, rong, new PaInvitingGuild(first, false));
        Assert.Equal(["asked Khác by Hoang"], await ToldAsync(rong));
        await AskAsync(services, kimi, new PqInvitingGuild("Rồng", first));
        Assert.Empty(await ToldAsync(rong));
        await ToldAsync(kimi, hoang);
        await AskAsync(services, rong, new PaInvitingGuild(second, true));
        Assert.Equal(["guild Hoang:3 Rồng:1", "rank 2", "online Lobby Lobby", "told YouJoined"], await ToldAsync(rong));
        Assert.Equal(["told InGuildAlready"], await ToldAsync(kimi));
        Assert.Equal(["guild Hoang:3 Rồng:1", "online Lobby Lobby", "told Accepted"], await ToldAsync(hoang));
        await AskAsync(services, rong, new PaInvitingGuild(first, true));
        Assert.Equal(["told YouAreInGuildAlready"], await ToldAsync(rong));
    }

    [Fact]
    public async Task TheLobbyAndTheRoomAskButNotTheChannelScreenAndLoggingOutForgetsTheInvitation()
    {
        var (services, _, guilds) = Services();
        await using var kimi = await ArriveAsync(services, ChannelId, "Kimi");
        await using var rong = await ArriveAsync(services, OtherChannelId, "Rồng");
        var guildId = await ShownAsync(services, guilds, kimi);

        // The channel screen has no guild panel to ask with.
        await AskAsync(services, kimi, new PqInvitingGuild("Rồng", guildId));
        Assert.Equal(["invite Invited"], await ToldAsync(kimi, rong));
        await rong.SendAsync(LobbyEntry);
        Assert.Equal(["forget", "asked RồngVàng by Kimi"], await ToldAsync(rong));
        await CreateAsync(rong);
        Assert.Equal(["asked RồngVàng by Kimi"], await ToldAsync(rong));

        services.Guilds.Leave(rong.Connection.Session);
        await AskAsync(services, rong, new PaInvitingGuild(guildId, true));
        Assert.Equal(["told YouCannotJoin"], await ToldAsync(kimi, rong));
        Assert.Null(await guilds.FindByMemberAsync(IdOf(rong), Cancel));
    }

    [Theory]
    [InlineData("full", "told GuildFull", "told GuildYouJoinIsFull")]
    [InlineData("left lately", "told LeftGuildLately", "told YouLeftGuildLately")]
    [InlineData("in a guild", "told InGuildAlready", "told YouAreInGuildAlready")]
    [InlineData("failing", "told Failed", "told YouCannotJoin")]
    [InlineData("closed", null, "told YouCannotJoin")]
    public async Task AnAcceptedInvitationThatCannotBeKeptIsToldToBothSides(string why, string? toInviter, string toInvited)
    {
        FailingGuildStore? store = null;
        var (services, _, guilds) = Services(mostMembers: why == "full" ? 1 : null, through: kept => store = new FailingGuildStore(kept));
        await using var kimi = await ArriveAsync(services, ChannelId, "Kimi");
        await using var rong = await InLobbyAsync(services, OtherChannelId, "Rồng");
        if (why == "left lately")
        {
            await guilds.FoundAsync(IdOf(rong), "Cũ_cũ", Cancel);
            await guilds.LeaveAsync(IdOf(rong), Cancel);
        }

        var guildId = await ShownAsync(services, guilds, kimi);
        await AskAsync(services, kimi, new PqInvitingGuild("Rồng", guildId));
        if (why == "in a guild")
        {
            await guilds.FoundAsync(IdOf(rong), "Khác", Cancel);
        }
        else if (why == "closed")
        {
            await AskAsync(services, kimi, new PqQuitGuild(3, IdOf(kimi)));
        }

        await ToldAsync(kimi, rong);
        store!.FailNext = why == "failing";
        await AskAsync(services, rong, new PaInvitingGuild(guildId, true));

        Assert.Equal([toInvited], await ToldAsync(rong));
        Assert.Equal(toInviter is null ? [] : [toInviter], await ToldAsync(kimi));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AMemberInAMatchSeesThePanelChangeWithNoDialog(bool onItsResult)
    {
        var (services, _, guilds) = Services();
        await using var kimi = await ArriveAsync(services, ChannelId, "Kimi");
        await using var rong = await InLobbyAsync(services, OtherChannelId, "Rồng");
        var guildId = await ShownAsync(services, guilds, kimi);
        await AskAsync(services, kimi, new PqInvitingGuild("Rồng", guildId));
        var place = onItsResult ? FriendLocation.Result : FriendLocation.Game;
        services.Friends.Move(kimi.Connection.Session, place);
        await ToldAsync(kimi, rong);

        await AskAsync(services, rong, new PaInvitingGuild(guildId, true));
        Assert.Equal(["guild Kimi:3 Rồng:1", $"online {place} Lobby"], await ToldAsync(kimi));

        // One expelled there loses its guild without a word, while its own requests are still answered.
        services.Friends.Move(rong.Connection.Session, place);
        await ToldAsync(kimi, rong);
        await AskAsync(services, kimi, new PqQuitGuild(1, IdOf(rong)));
        Assert.Equal(["forget"], await ToldAsync(rong));
        Assert.Equal(["guild Kimi:3", $"online {place}", "quit Expelled Rồng"], await ToldAsync(kimi), Named(kimi, rong));
    }

    [Fact]
    public async Task AMemberLeavesAtOnceTheMasterOnlyLastAndThenTheGuildIsNoMore()
    {
        var (services, _, guilds) = Services();
        await using var kimi = await ArriveAsync(services, ChannelId, "Kimi");
        await using var rong = await ArriveAsync(services, OtherChannelId, "Rồng");
        await using var watcher = await InLobbyAsync(services, OtherChannelId, "Linh");
        await ShownAsync(services, guilds, kimi, rong);
        await UntilQuietAsync(watcher);

        await AskAsync(services, kimi, new PqQuitGuild(3, IdOf(kimi)));
        Assert.Equal(["quit IsMaster Kimi"], await ToldAsync(kimi, rong), Named(kimi, rong));

        await AskAsync(services, rong, new PqQuitGuild(1, IdOf(rong)));
        Assert.Equal(["quit Left Rồng"], await ToldAsync(rong), Named(kimi, rong));
        Assert.Equal(["guild Kimi:3", "online Lobby"], await ToldAsync(kimi));
        Assert.Equal([(IdOf(rong), "")], await NamesSeenAsync(watcher));

        // Its client has no guild now, and would fail on anything more about one.
        services.Friends.Move(kimi.Connection.Session, FriendLocation.Room);
        services.Friends.Move(rong.Connection.Session, FriendLocation.Room);
        Assert.Equal(["online Room"], await ToldAsync(kimi));
        Assert.Empty(await ToldAsync(rong));

        await AskAsync(services, kimi, new PqQuitGuild(3, IdOf(kimi)));
        Assert.Equal(["quit Left Kimi"], await ToldAsync(kimi), Named(kimi, rong));
        await AskAsync(services, rong, new PqMakeGuild(GuildName));
        Assert.Contains("made Made", await ToldAsync(rong));
        await AskAsync(services, kimi, new PqQuitGuild(3, IdOf(kimi)));
        Assert.Equal(["quit Failed Kimi"], await ToldAsync(kimi), Named(kimi, rong));
    }

    [Fact]
    public async Task ExpellingNeedsTheRightAndALowerGradeAndReachesAMemberWhoIsOffline()
    {
        var (services, characters, guilds) = Services();
        await using var kimi = await ArriveAsync(services, ChannelId, "Kimi");
        await using var hanh = await ArriveAsync(services, ChannelId, "Hanh");
        await using var rong = await ArriveAsync(services, OtherChannelId, "Rồng");
        await using var watcher = await InLobbyAsync(services, OtherChannelId, "Linh");
        var offline = await OfflineAsync(characters, "Vắng");
        await ShownAsync(services, guilds, kimi, hanh, rong);
        await guilds.JoinAsync((await guilds.FindByMemberAsync(IdOf(kimi), Cancel))!.GuildId, offline, Cancel);
        await guilds.ChangeGradeAsync(IdOf(kimi), IdOf(hanh), promote: true, Cancel);
        await UntilQuietAsync(watcher);

        foreach (var (asker, target, expected) in ((Player, uint, string)[])
                 [
                     (rong, offline, "NotAllowed"), (hanh, IdOf(kimi), "IsMaster"), (kimi, IdOf(watcher), "Failed"), (watcher, IdOf(rong), "Failed"),
                 ])
        {
            await AskAsync(services, asker, new PqQuitGuild(1, target));
            Assert.Equal([$"quit {expected} {target}"], await ToldAsync(kimi, hanh, rong, watcher));
        }

        await AskAsync(services, hanh, new PqQuitGuild(1, IdOf(rong)));
        Assert.Equal([$"quit Expelled {IdOf(rong)}"], await ToldAsync(rong));
        Assert.Equal(["guild Kimi:3 Hanh:2 Vắng:1", "online Lobby Lobby", $"quit Expelled {IdOf(rong)}"], await ToldAsync(hanh));
        Assert.Equal(["guild Kimi:3 Hanh:2 Vắng:1", "online Lobby Lobby"], await ToldAsync(kimi));
        Assert.Equal([(IdOf(rong), "")], await NamesSeenAsync(watcher));

        await AskAsync(services, kimi, new PqQuitGuild(1, offline));
        Assert.Equal(["guild Kimi:3 Hanh:2", "online Lobby Lobby", $"quit Expelled {offline}"], await ToldAsync(kimi));
        Assert.Null(await guilds.FindByMemberAsync(offline, Cancel));
    }

    [Fact]
    public async Task GradesAndTheMasterChangeInEveryMembersPanel()
    {
        var (services, _, guilds) = Services();
        await using var kimi = await ArriveAsync(services, ChannelId, "Kimi");
        await using var rong = await ArriveAsync(services, OtherChannelId, "Rồng");
        await ShownAsync(services, guilds, kimi, rong);

        foreach (var (asker, request, shown, answer) in ((Player, IPacket, string?, string)[])
                 [
                     (rong, new PqGuildMemberGrade(IdOf(kimi), false), null, "grade Failed"),
                     (kimi, new PqGuildMemberGrade(IdOf(rong), true), "guild Kimi:3 Rồng:2", "grade Changed"),
                     (kimi, new PqGuildMemberGrade(IdOf(rong), true), null, "grade OnlyMasterIsHigher"),
                     (kimi, new PqGuildMemberGrade(IdOf(rong), false), "guild Kimi:3 Rồng:1", "grade Changed"),
                     (kimi, new PqGuildMemberGrade(IdOf(rong), false), null, "grade Failed"),
                     (rong, new PqSetGuildMaster(IdOf(rong)), null, "master Failed"),
                     (kimi, new PqSetGuildMaster(IdOf(rong)), "guild Kimi:2 Rồng:3", "master HandedOver"),
                     (kimi, new PqSetGuildMaster(IdOf(rong)), null, "master Failed"),
                 ])
        {
            await AskAsync(services, asker, request);
            string[] toOther = shown is null ? [] : [shown];
            Assert.Equal((string[])[.. toOther, answer], await ToldAsync(asker));
            Assert.Equal(toOther, await ToldAsync(asker == kimi ? rong : kimi));
        }

        Assert.Equal(IdOf(rong), (await guilds.FindByMemberAsync(IdOf(kimi), Cancel))!.Master.CharacterId);
    }

    [Fact]
    public async Task ANewNoticeReachesEveryMemberAndARefusedOneIsAnsweredAllTheSame()
    {
        FailingGuildStore? store = null;
        var (services, _, guilds) = Services(through: kept => store = new FailingGuildStore(kept));
        await using var kimi = await ArriveAsync(services, ChannelId, "Kimi");
        await using var rong = await ArriveAsync(services, OtherChannelId, "Rồng");
        await ShownAsync(services, guilds, kimi, rong);

        await AskAsync(services, kimi, new PqSetGuildMessage("Chào mọi người"));
        Assert.Equal(["notice Chào mọi người", "notice answered"], await ToldAsync(kimi));
        Assert.Equal(["notice Chào mọi người"], await ToldAsync(rong));

        await AskAsync(services, rong, new PqSetGuildMessage("Của tôi"));
        await AskAsync(services, kimi, new PqSetGuildMessage(new string('x', Guild.LongestNotice + 1)));
        store!.FailNext = true;
        await AskAsync(services, kimi, new PqSetGuildMessage("Hỏng"));
        Assert.Equal(["notice answered"], await ToldAsync(rong));
        Assert.Equal(["notice answered", "notice answered"], await ToldAsync(kimi));

        // Whoever enters next is shown the notice as it is, and so is everyone at the next change.
        rong.Connection.Session.Rename(IdOf(rong), "Phương");
        Assert.Equal("Chào mọi người", (await kimi.ReceiveAsync(PcUpdateGuild.TryRead)).Guild.Notice);
    }

    [Fact]
    public async Task EveryRequestTheStoreFailsIsAnsweredOnceAndChangesNothing()
    {
        FailingGuildStore? store = null;
        var (services, _, guilds) = Services(through: kept => store = new FailingGuildStore(kept));
        await using var kimi = await ArriveAsync(services, ChannelId, "Kimi");
        await using var rong = await ArriveAsync(services, OtherChannelId, "Rồng");
        await ShownAsync(services, guilds, kimi, rong);
        var before = await guilds.FindByMemberAsync(IdOf(kimi), Cancel);

        foreach (var (asker, request, expected) in ((Player, IPacket, string)[])
                 [
                     (rong, new PqQuitGuild(1, IdOf(rong)), $"quit Failed {IdOf(rong)}"),
                     (kimi, new PqQuitGuild(1, IdOf(rong)), $"quit Failed {IdOf(rong)}"),
                     (kimi, new PqGuildMemberGrade(IdOf(rong), true), "grade Failed"),
                     (kimi, new PqSetGuildMaster(IdOf(rong)), "master Failed"),
                 ])
        {
            store!.FailNext = true;
            await AskAsync(services, asker, request);
            Assert.Equal([expected], await ToldAsync(kimi, rong));
        }

        Assert.Equal(before!.Members, (await guilds.FindByMemberAsync(IdOf(kimi), Cancel))!.Members);
    }

    private static uint IdOf(Player player) => player.CharacterIds[0];

    private static PqLobbyEnter LobbyEntry { get; } = new(FromChannelMove: 0, ArenaTeamMode: 0xFF, ArenaTeamKey: 0xFFFFFFFF);

    private static async Task EnterAnyLobbyAsync(Player player)
    {
        await player.SendAsync(LobbyEntry);
        await UntilQuietAsync(player);
    }

    private static async Task<Player> InLobbyAsync(SessionServices services, ushort channelId, params string[] names)
    {
        var player = await ArriveAsync(services, channelId, names);
        await EnterAnyLobbyAsync(player);
        return player;
    }

    // Founds a guild whose members then enter their lobbies for the first time, and so are shown it.
    private static async Task<uint> ShownAsync(SessionServices services, InMemoryGuildStore guilds, Player master, params Player[] members)
    {
        var guildId = await FoundedAsync(guilds, IdOf(master), [.. members.Select(IdOf)]);
        foreach (var member in (Player[])[master, .. members])
        {
            await EnterAnyLobbyAsync(member);
        }

        foreach (var member in (Player[])[master, .. members])
        {
            await UntilQuietAsync(member);
        }

        return guildId;
    }

    // Asks about guilds. No answer may be on the messenger, which the client can lose meanwhile.
    private static async Task AskAsync(SessionServices services, Player player, IPacket request) =>
        Assert.Empty(await OnMessengerAsync(services, player, request));

    // Has the server handle a packet as though the player's messenger had sent it, and returns what it answers there.
    // The messenger is its first character's, unless characterId names another.
    private static async Task<IReadOnlyList<IPacket>> OnMessengerAsync(SessionServices services, Player player, IPacket packet, uint? characterId = null)
    {
        var body = new ArrayBufferWriter<byte>();
        packet.Write(body);
        var answers = new List<IPacket>();
        await services.MessengerDispatcher.DispatchAsync(player.Connection.Session, characterId ?? IdOf(player), body.WrittenSpan, answers.Add, Cancel);
        return answers;
    }

    // What the players were told of guilds until now, one after the other, in short.
    private static async Task<string[]> ToldAsync(params Player[] players)
    {
        var told = new List<string>();
        foreach (var player in players)
        {
            told.AddRange((await UntilQuietAsync(player)).Select(InShort).OfType<string>());
        }

        return [.. told];
    }

    private static string? InShort(byte[] body) =>
        PcUpdateGuild.TryRead(body).Packet is { } shown ? $"guild {string.Join(' ', shown.Guild.Members.Select(member => $"{member.Name}:{member.GroupId}"))}"
        : PcUpdateGuildRank.TryRead(body).Packet is { } rank ? $"rank {rank.Rank}{(rank.Points > 0 ? $" with {rank.Points}" : string.Empty)}"
        : PcAffectGP.TryRead(body).Packet is { } earned ? $"earned {earned.Points}"
        : PcNotifyConnect.TryRead(body).Packet is { } online ? $"online {string.Join(' ', online.Members.Select(member => member.Location))}"
        : PcNotifyChange.TryRead(body).Succeeded ? "forget"
        : PcInvitingGuild.TryRead(body).Packet is { } asked ? $"asked {asked.GuildName} by {asked.InviterName}"
        : PcInvitedGuild.TryRead(body).Packet is { } ended ? $"told {ended.Result}"
        : PrInvitingGuild.TryRead(body).Packet is { } invited ? $"invite {invited.Result}"
        : PrMakeGuild.TryRead(body).Packet is { } made ? $"made {made.Result}"
        : PrQuitGuild.TryRead(body).Packet is { } quit ? $"quit {quit.Result} {quit.CharacterId}"
        : PrGuildMemberGrade.TryRead(body).Packet is { } grade ? $"grade {grade.Result}"
        : PrSetGuildMaster.TryRead(body).Packet is { } master ? $"master {master.Result}"
        : PcUpdateGuildMessage.TryRead(body).Packet is { } notice ? $"notice {notice.Notice}"
        : PrSetGuildMessage.TryRead(body).Succeeded ? "notice answered"
        : PcChatMsg.TryRead(body).Packet is { } line ? $"{line.Message.Type} {line.Message.SenderName}: {line.Message.Text}"
        : null;

    // Compares with the characters' ids in place of their names.
    private static EqualityComparer<string> Named(params Player[] players) => EqualityComparer<string>.Create((expected, actual) =>
        expected == actual || players.Any(player => expected?.Replace(player.Characters[0].Name, $"{IdOf(player)}", StringComparison.Ordinal) == actual));

    // The guild names the lobby showed the player anew, each with its character.
    private static async Task<(uint CharacterId, string GuildName)[]> NamesSeenAsync(Player player) =>
        [.. (await UntilQuietAsync(player)).Select(body => PcLobbyUpdateUserList.TryRead(body).Packet).OfType<PcLobbyUpdateUserList>()
            .SelectMany(update => update.Characters).Select(character => (character.CharacterId, character.GuildName))];
}
