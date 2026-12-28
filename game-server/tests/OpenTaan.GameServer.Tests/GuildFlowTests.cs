using Microsoft.Extensions.Options;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Guilds;
using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol.Accounts;
using OpenTaan.Protocol.Characters;
using OpenTaan.Protocol.Friends;
using OpenTaan.Protocol.GamePlay;
using OpenTaan.Protocol.Guilds;
using OpenTaan.Protocol.Lobby;
using OpenTaan.Protocol.Results;
using OpenTaan.Protocol.Rooms;
using static OpenTaan.Tests.GameServer.Matching;
using static OpenTaan.Tests.GameServer.Playing;

namespace OpenTaan.Tests.GameServer;

/// <summary>What members are shown of their guild, and told as it changes, through real sessions on loopback sockets.</summary>
public sealed partial class GuildFlowTests
{
    private const string GuildName = "RồngVàng";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AMemberIsShownItsGuildOnItsFirstLobbyEntryAndToldWhereTheOthersAre()
    {
        var (services, characters, guilds) = Services();
        await using var kimi = await ArriveAsync(services, ChannelId, "Kimi");
        await using var rong = await ArriveAsync(services, OtherChannelId, "Rồng");
        var offline = await OfflineAsync(characters, "Hanh");
        var (kimiId, rongId) = (kimi.CharacterIds[0], rong.CharacterIds[0]);
        var guildId = await FoundedAsync(guilds, kimiId, rongId, offline);
        await guilds.ChangeGradeAsync(kimiId, rongId, promote: true, Cancel);
        await guilds.SetNoticeAsync(kimiId, "Chào mọi người", Cancel);
        var guild = new PcUpdateGuild(new GuildInfo(guildId, GuildName, "Chào mọi người", kimiId,
            [new GuildGroup(3, "Chủ guild", (GuildRights)0x9D), new GuildGroup(2, "Phó guild", (GuildRights)0x15), new GuildGroup(1, "Thành viên", 0)],
            [new GuildMember(kimiId, 3, "Kimi", 1), new GuildMember(rongId, 2, "Rồng", 1), new GuildMember(offline, 1, "Hanh", 1)]));

        // A player still on its channel screen is online, on the server.
        await EnterWithGuildAsync(kimi, guild, Online((kimiId, "Lobby"), (rongId, "Server")));
        await EnterWithGuildAsync(rong, guild, Online((kimiId, "Lobby"), (rongId, "Lobby")));
        Assert.Equal(Online((kimiId, "Lobby"), (rongId, "Lobby")), await kimi.ReceiveAsync(PcNotifyConnect.TryRead));
        await QuietAsync(kimi, rong);

        await CreateAsync(rong);
        var inRoom = Online((kimiId, "Lobby"), (rongId, "Room"));
        Assert.Equal(inRoom, await kimi.ReceiveAsync(PcNotifyConnect.TryRead));
        Assert.Contains(await UntilQuietAsync(rong), body => PcNotifyConnect.TryRead(body).Packet is { } told && told.Equals(inRoom));

        // Entering a lobby again shows the guild no second time.
        await rong.SendAsync(new PqGameSessionLeave(RoomNumber: 0, Reason: 0));
        await UntilQuietAsync(rong);
        await EnterLobbyAsync(rong);
        await QuietAsync(rong);
        await UntilQuietAsync(kimi);

        // Hidden from friends is not hidden from the guild.
        services.Friends.ChangeState(rong.Connection.Session, rongId, hide: true);
        await rong.ReceiveAsync(PrMyStateChange.TryRead);
        await QuietAsync(kimi, rong);

        await rong.DisposeAsync();
        Assert.Equal(Online((kimiId, "Lobby")), await kimi.ReceiveAsync(PcNotifyConnect.TryRead));
        await QuietAsync(kimi);
    }

    [Fact]
    public async Task APlayerInNoGuildIsToldOnceToForgetAnyItsClientStillHas()
    {
        var (services, _, _) = Services();
        await using var kimi = await ArriveAsync(services, ChannelId, "Kimi", "Rồng");

        // The helper reads it on the first entry, and would fail on it at the second.
        await EnterLobbyAsync(kimi);
        await QuietAsync(kimi);
        await EnterLobbyAsync(kimi);
        await QuietAsync(kimi);

        // Selecting the same characters again changes nothing.
        await kimi.SendAsync(new PqSelectCharacter([.. kimi.CharacterIds]));
        await kimi.ReceiveAsync(PrSelectCharacter.TryRead);
        await EnterLobbyAsync(kimi);
        await QuietAsync(kimi);
    }

    [Fact]
    public async Task ANewCharacterOnTheSameLoginIsToldForItself()
    {
        var (services, _, _) = Services();
        await using var kimi = await ArriveAsync(services, ChannelId, "Kimi");
        await EnterLobbyAsync(kimi);

        await kimi.SendAsync(new PqDelCharacter(0, kimi.CharacterIds[0]));
        Assert.Equal(DeleteCharacterStatus.Deleted, (await kimi.ReceiveAsync(PrDelCharacter.TryRead)).Status);
        await kimi.SendAsync(new PqNewCharacter(0, "Linh", new AppearanceSlot[AppearanceSlot.Count]));
        var linh = Assert.Single((await kimi.ReceiveAsync(PrNewCharacter.TryRead)).Catalog!.Characters);
        await kimi.SendAsync(new PqSelectCharacter([linh.CharacterId]));
        await kimi.ReceiveAsync(PrSelectCharacter.TryRead);
        await kimi.SendAsync(new PqLobbyEnter(FromChannelMove: 0, ArenaTeamMode: 0xFF, ArenaTeamKey: 0xFFFFFFFF));

        Assert.Contains(await UntilQuietAsync(kimi),
            body => PcNotifyChange.TryRead(body).Packet is { } told && told == new PcNotifyChange(PcNotifyChange.ForgetGuild, linh.CharacterId));
    }

    [Fact]
    public async Task OnlyAPlayersFirstCharacterShowsItsGuildThoughTheSecondIsSeenOnline()
    {
        var (services, _, guilds) = Services();
        await using var kimi = await ArriveAsync(services, ChannelId, "Kimi");
        await using var two = await ArriveAsync(services, OtherChannelId, "Linh", "Rồng");
        var (kimiId, secondId) = (kimi.CharacterIds[0], two.CharacterIds[1]);
        await FoundedAsync(guilds, kimiId, secondId);

        // The helper checks that the first character is told it has no guild, and nothing more comes.
        await EnterLobbyAsync(two);
        await QuietAsync(two);

        await EnterWithGuildAsync(kimi, guild: null, Online((kimiId, "Lobby"), (secondId, "Lobby")));
        await CreatedAsync(two);
        Assert.Equal(Online((kimiId, "Lobby"), (secondId, "Room")), await kimi.ReceiveAsync(PcNotifyConnect.TryRead));
        await QuietAsync(kimi, two);
    }

    [Fact]
    public async Task ALevelAMatchPaidReachesTheGuildWithWhereItsMembersAreAfterIt()
    {
        var rewards = SessionHarness.ShippedRewardOptions();
        rewards.TeamMatchExperience = LevelTable.FirstLevelCost;
        var (services, _, guilds) = Services(rewards: rewards);
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await using var watcher = await ArriveAsync(services, OtherChannelId, "Linh");
        var (hostId, watcherId) = (host.CharacterIds[0], watcher.CharacterIds[0]);
        await FoundedAsync(guilds, watcherId, hostId);
        await EnterWithGuildAsync(watcher, guild: null, Online((watcherId, "Lobby"), (hostId, "Server")));

        // The host never entered a lobby, so it is shown no guild and told nothing of one.
        await TeamRoomAsync(host, guest);
        await StartedAsync(host, host, guest);
        await guest.SendAsync(new PcGamePlayGiveUp());
        await host.ReceiveAsync(PcResultSetReward.TryRead);
        await host.ReceiveAsync(PcGameSessionEndGame.TryRead);
        Assert.Equal(2, (await host.ReceiveAsync(PcUpdateExp.TryRead)).Level);

        foreach (var location in (string[])["Room", "Game", "Result"])
        {
            Assert.Equal(Online((watcherId, "Lobby"), (hostId, location)), await watcher.ReceiveAsync(PcNotifyConnect.TryRead));
        }

        Assert.Equal(new PcFriendLevelUpdate(hostId, 2, LevelUpdateList.Guild), await watcher.ReceiveAsync(PcFriendLevelUpdate.TryRead));
        Assert.Equal(Online((watcherId, "Lobby"), (hostId, "Result")), await watcher.ReceiveAsync(PcNotifyConnect.TryRead));
        Assert.Equal(new PcUpdateGuildRank(1, 10), await watcher.ReceiveAsync(PcUpdateGuildRank.TryRead));
        await QuietAsync(watcher);
    }

    [Fact]
    public async Task ANewNameOrLevelIsToldOnceAndAnUnchangedOneNever()
    {
        var (services, characters, guilds) = Services();
        await using var kimi = await ArriveAsync(services, ChannelId, "Kimi");
        await using var rong = await ArriveAsync(services, OtherChannelId, "Rồng");
        var (kimiId, rongId) = (kimi.CharacterIds[0], rong.CharacterIds[0]);
        await FoundedAsync(guilds, kimiId, rongId);
        await EnterWithGuildAsync(kimi, guild: null, Online((kimiId, "Lobby"), (rongId, "Server")));

        rong.Connection.Session.Rename(rongId, "Phương");
        var renamed = (await kimi.ReceiveAsync(PcUpdateGuild.TryRead)).Guild;
        Assert.Equal(["Kimi", "Phương"], renamed.Members.Select(member => member.Name));
        rong.Connection.Session.Rename(rongId, "Phương");
        await QuietAsync(kimi);

        // As a reward outside a match raises a level, and as clothes put on change none.
        var now = (await characters.FindByIdAsync(rongId, Cancel))!;
        services.Rooms.Refresh(rong.Connection.Session, now.WithProgress(CharacterProgress.Of(now.Info).WithExperience(LevelTable.FirstLevelCost)));
        Assert.Equal(new PcFriendLevelUpdate(rongId, 2, LevelUpdateList.Guild), await kimi.ReceiveAsync(PcFriendLevelUpdate.TryRead));
        await kimi.ReceiveAsync(PcNotifyConnect.TryRead);
        services.Rooms.Refresh(rong.Connection.Session, now.WithProgress(CharacterProgress.Of(now.Info).WithExperience(LevelTable.FirstLevelCost)));
        await QuietAsync(kimi);
    }

    [Fact]
    public async Task AGuildItsLastPlayerOnlineLeftIsReadAgainForTheNext()
    {
        var (services, _, guilds) = Services();
        await using var kimi = await ArriveAsync(services, ChannelId, "Kimi");
        await using var rong = await ArriveAsync(services, OtherChannelId, "Rồng");
        var (kimiId, rongId) = (kimi.CharacterIds[0], rong.CharacterIds[0]);
        await FoundedAsync(guilds, kimiId, rongId);
        await EnterWithGuildAsync(kimi, guild: null, Online((kimiId, "Lobby"), (rongId, "Server")));
        await kimi.DisposeAsync();
        await kimi.Connection.ClosedReason();
        await guilds.SetNoticeAsync(kimiId, "Mới", Cancel);

        var shown = await EnterWithGuildAsync(rong, guild: null, Online((rongId, "Lobby")));

        Assert.Equal("Mới", shown.Notice);
    }

    [Fact]
    public async Task ALobbyListsEachCharacterWithItsGuild()
    {
        var (services, _, guilds) = Services();
        await using var kimi = await ArriveAsync(services, ChannelId, "Kimi");
        await using var watcher = await ArriveAsync(services, ChannelId, "Linh");
        await FoundedAsync(guilds, kimi.CharacterIds[0]);
        await EnterWithGuildAsync(kimi, guild: null, Online((kimi.CharacterIds[0], "Lobby")));

        var (_, listed) = await EnterListedLobbyAsync(watcher, kimi);

        Assert.Equal([(kimi.CharacterIds[0], GuildName), (watcher.CharacterIds[0], "")],
            listed.Characters.Select(character => (character.CharacterId, character.GuildName)).OrderBy(entry => entry.CharacterId));
    }

    private static (SessionServices Services, InMemoryCharacterStore Characters, InMemoryGuildStore Guilds) Services(
        OpenTaan.GameServer.Matches.RewardOptions? rewards = null, TimeProvider? time = null, int? mostMembers = null,
        Func<IGuildStore, IGuildStore>? through = null)
    {
        var characters = new InMemoryCharacterStore();
        var settings = SessionHarness.ShippedGuildOptions();
        (settings.MinimumLevel, settings.FoundingCost) = (1, 0);
        settings.MostMembers = mostMembers ?? settings.MostMembers;
        var guilds = new InMemoryGuildStore(characters, Options.Create(settings), time);
        return (SessionHarness.Services(requireRegistration: false, characterStore: characters, guildStore: through?.Invoke(guilds) ?? guilds,
            guildOptions: settings, channelOptions: Channels(), rewardOptions: rewards, time: time), characters, guilds);
    }

    private static async Task<uint> FoundedAsync(InMemoryGuildStore guilds, uint master, params uint[] members)
    {
        var founding = await guilds.FoundAsync(master, GuildName, Cancel);
        Assert.Equal(GuildOutcome.Done, founding.Outcome);
        foreach (var member in members)
        {
            Assert.Equal(GuildOutcome.Done, (await guilds.JoinAsync(founding.Guild!.GuildId, member, Cancel)).Outcome);
        }

        return founding.Guild!.GuildId;
    }

    // A character no one is playing, of an account no login makes.
    private static async Task<uint> OfflineAsync(InMemoryCharacterStore characters, string name)
    {
        const uint Account = 900_001;
        var bar = LevelTable.BarAt(1)!.Value;
        return (await characters.CreateAsync(Account, name, id => new Character(
            Account,
            new CharacterInfo(id, name, 1, bar.Floor, bar.Floor, bar.Ceiling, 0, Gender.Male, 0, 0, 0, 0, 0, 0, 0, 0, 0, string.Empty),
            Character.AppearanceOf(Gender.Male, id, 1, new AppearanceSlot[AppearanceSlot.Count])), Cancel)).Character!.CharacterId;
    }

    private static PcNotifyConnect Online(params (uint CharacterId, string Location)[] members) =>
        new([.. members.Select(member => new OnlineGuildMember(member.CharacterId, member.Location))]);

    // Enters a lobby for the first time as a member of a guild, and reads the guild, its
    // place and who is online, in the order the client needs them.
    private static async Task<GuildInfo> EnterWithGuildAsync(Player player, PcUpdateGuild? guild, PcNotifyConnect online)
    {
        await player.SendAsync(new PqLobbyEnter(FromChannelMove: 0, ArenaTeamMode: 0xFF, ArenaTeamKey: 0xFFFFFFFF));
        await player.ReceiveAsync(PrLobbyEnter.TryRead);
        await player.ReceiveAsync(PcLobbyInitRoomList.TryRead);
        await player.ReceiveAsync(PcLobbyInitUserList.TryRead);
        await player.ReceiveAsync(PcFriendFirst.TryRead);
        await player.ReceiveAsync(PcFriendList.TryRead);
        player.ToldOfGuild = true;

        var shown = await player.ReceiveAsync(PcUpdateGuild.TryRead);
        Assert.Equal(guild ?? shown, shown);
        Assert.Equal(new PcUpdateGuildRank(1, 0), await player.ReceiveAsync(PcUpdateGuildRank.TryRead));
        Assert.Equal(online, await player.ReceiveAsync(PcNotifyConnect.TryRead));
        return shown.Guild;
    }
}
