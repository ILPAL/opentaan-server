using OpenTaan.GameServer.Matches;
using OpenTaan.Protocol.GamePlay;
using OpenTaan.Protocol.Guilds;
using OpenTaan.Protocol.Matches;
using OpenTaan.Protocol.Rooms;
using static OpenTaan.Tests.GameServer.Matching;
using static OpenTaan.Tests.GameServer.Playing;

namespace OpenTaan.Tests.GameServer;

/// <summary>What matches earn guilds, and who is told of it.</summary>
public sealed partial class GuildFlowTests
{
    [Fact]
    public async Task AMatchEarnsBothSidesGuildsPointsAndEveryMemberSeesWhereTheyStand()
    {
        var (services, _, guilds) = Services();
        await using var kimi = await ArriveAsync(services, ChannelId, "Kimi");
        await using var rong = await ArriveAsync(services, ChannelId, "Rồng");
        await using var hanh = await ArriveAsync(services, OtherChannelId, "Hanh");
        await using var watcher = await InLobbyAsync(services, OtherChannelId, "Linh");
        await guilds.FoundAsync(IdOf(rong), "Khác", Cancel);
        await EnterAnyLobbyAsync(rong);
        await ShownAsync(services, guilds, kimi, hanh);

        await PlayAsync(kimi, rong, guestGivesUp: false);

        // Only whoever earned points is told how many. The younger guild is ahead now.
        Assert.Equal(["earned 10", "rank 1 with 10"], await ToldOfPointsAsync(kimi, "rank 1 with 10"));
        Assert.Equal(["earned 5", "rank 2 with 5"], await ToldOfPointsAsync(rong, "rank 2 with 5"));
        Assert.Equal(["rank 1 with 10"], await ToldOfPointsAsync(hanh, "rank 1 with 10"));
        Assert.Empty(await ToldAsync(watcher));
        Assert.Equal((1u, 10u), await StandingAsync(guilds, hanh));
    }

    [Fact]
    public async Task APlayerWhoGivesUpEarnsNothingButItsGuildSeesItsPlaceChange()
    {
        var (services, _, guilds) = Services();
        await using var kimi = await ArriveAsync(services, ChannelId, "Kimi");
        await using var rong = await ArriveAsync(services, ChannelId, "Rồng");
        await guilds.FoundAsync(IdOf(rong), "Khác", Cancel);
        await EnterAnyLobbyAsync(rong);
        await ShownAsync(services, guilds, kimi);

        await PlayAsync(kimi, rong, guestGivesUp: true);

        Assert.Equal(["earned 10", "rank 1 with 10"], await ToldOfPointsAsync(kimi, "rank 1 with 10"));
        Assert.Equal(["rank 2"], await ToldOfPointsAsync(rong, "rank 2"));
        Assert.Equal((2u, 0u), await StandingAsync(guilds, rong));
    }

    [Fact]
    public async Task PointsFoundByAnotherChangeAreShownWithItAndASecondCharactersAreNotNamed()
    {
        var (services, characters, guilds) = Services();
        await using var kimi = await ArriveAsync(services, ChannelId, "Kimi");
        await using var two = await ArriveAsync(services, OtherChannelId, "Linh", "Rồng");
        await ShownAsync(services, guilds, kimi);
        var guildId = (await guilds.FindByMemberAsync(IdOf(kimi), Cancel))!.GuildId;
        await guilds.JoinAsync(guildId, two.CharacterIds[1], Cancel);
        await EnterAnyLobbyAsync(two);

        // Kept, but how the guilds stand was never read, as when that fails.
        await characters.KeepMatchAsync(new MatchRecord(Guid.NewGuid(), 1, 11, 3, null, 1, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch,
            [new MatchPayment(two.CharacterIds[1], 0, MatchEnding.Played, true, 0, 0) { GuildPoints = 10 }]), Cancel);
        await ToldAsync(kimi, two);
        await AskAsync(services, kimi, new PqGuildMemberGrade(two.CharacterIds[1], true));
        Assert.Equal(["rank 1 with 10", "guild Kimi:3 Rồng:2", "grade Changed"], await ToldAsync(kimi));

        // The client has a guild for its first character alone, and this one's is not it.
        services.Guilds.PointsEarned(two.CharacterIds[1], 10);
        Assert.Empty(await ToldAsync(two));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AGuildThatClosesMovesTheOthersUpUnlessThatCannotBeRead(bool fails)
    {
        FailingGuildStore? store = null;
        var (services, _, guilds) = Services(through: kept => store = new FailingGuildStore(kept));
        await using var kimi = await ArriveAsync(services, ChannelId, "Kimi");
        await using var rong = await ArriveAsync(services, OtherChannelId, "Rồng");
        await ShownAsync(services, guilds, kimi);
        await guilds.FoundAsync(IdOf(rong), "Khác", Cancel);
        await EnterAnyLobbyAsync(rong);
        store!.FailStandings = fails;

        await AskAsync(services, kimi, new PqQuitGuild(3, IdOf(kimi)));

        Assert.Equal([$"quit Left {IdOf(kimi)}"], await ToldAsync(kimi));
        Assert.Equal(fails ? [] : ["rank 1"], await ToldAsync(rong));

        // Nothing changed since, so nothing is said again.
        store.FailStandings = false;
        await services.Guilds.ShowStandingsAsync();
        await services.Guilds.ShowStandingsAsync();
        Assert.Equal(fails ? ["rank 1"] : [], await ToldAsync(rong));
    }

    // Plays a match of one against one that the host wins, its shot making a ghost of the
    // guest unless that gives up. What a match itself tells is other tests' to check.
    private static async Task PlayAsync(Player host, Player guest, bool guestGivesUp)
    {
        await CreateAsync(host, Requested(gameMode: GameMode.Items));
        var room = (await UntilQuietAsync(host)).Select(body => PcGameSessionInit.TryRead(body).Packet).OfType<PcGameSessionInit>().Single();
        await EnterAsync(guest, room.Room.RoomNumber);
        await guest.SendAsync(new PqGameSessionReady(IsReady: true));
        await UntilQuietAsync(guest);
        await host.SendAsync(new PqGameSessionStartGame());
        await UntilQuietAsync(host);
        await UntilQuietAsync(guest);
        if (guestGivesUp)
        {
            await guest.SendAsync(new PcGamePlayGiveUp());
            return;
        }

        await host.SendAsync(Loading(0));
        await UntilQuietAsync(host);
        await guest.SendAsync(Loading(2));
        await UntilQuietAsync(guest);
        await host.SendAsync(Shot(0));
        await UntilQuietAsync(host);
        await guest.SendAsync(new PqGamePlayMakeGhost(2));
        await UntilQuietAsync(guest);
        await FinishedAsync(0, host, guest);
    }

    // What a player is told of its guild's points, up to and with the last expected.
    private static async Task<string[]> ToldOfPointsAsync(Player player, string last)
    {
        var told = new List<string>();
        while (told.LastOrDefault() != last)
        {
            if (InShort(await player.Client.ReceiveBodyAsync()) is { } packet && !packet.StartsWith("online", StringComparison.Ordinal))
            {
                told.Add(packet);
            }
        }

        return [.. told];
    }

    private static async Task<(uint Place, uint Points)> StandingAsync(OpenTaan.GameServer.Guilds.InMemoryGuildStore guilds, Player member)
    {
        var guild = (await guilds.FindByMemberAsync(IdOf(member), Cancel))!;
        return (guild.Place, guild.Points);
    }
}
