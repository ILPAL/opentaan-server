using OpenTaan.GameServer.Friends;
using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol;
using OpenTaan.Protocol.Chat;
using OpenTaan.Protocol.Guilds;
using static OpenTaan.Tests.GameServer.Playing;

namespace OpenTaan.Tests.GameServer;

/// <summary>Chat lines to a guild, which the client sends on its messenger and shows to whoever is sent them.</summary>
public sealed partial class GuildFlowTests
{
    [Fact]
    public async Task ALineReachesEveryOtherMemberWhereverItIsAndNoOneElse()
    {
        var (services, characters, guilds) = Services();
        await using var kimi = await ArriveAsync(services, ChannelId, "Kimi", "Hoai");
        await using var hanh = await ArriveAsync(services, ChannelId, "Hanh");
        await using var rong = await ArriveAsync(services, OtherChannelId, "Rồng");
        await using var linh = await ArriveAsync(services, OtherChannelId, "Linh");
        await using var watcher = await InLobbyAsync(services, ChannelId, "Hoang");
        await using var other = await ArriveAsync(services, ChannelId, "Dung");
        await guilds.FoundAsync(IdOf(other), "Khác", Cancel);
        await EnterAnyLobbyAsync(other);
        var guildId = await ShownAsync(services, guilds, kimi, hanh, rong, linh);
        await guilds.JoinAsync(guildId, await OfflineAsync(characters, "Vắng"), Cancel);
        services.Friends.Move(rong.Connection.Session, FriendLocation.Room);
        services.Friends.Move(linh.Connection.Session, FriendLocation.Game);
        await ToldAsync(kimi, hanh, rong, linh, watcher, other);

        // Whatever name and ids a line comes with, it is its speaker's first character's.
        Assert.Empty(await OnMessengerAsync(services, kimi,
            new PcChatMsg(new ChatMsg(ChatType.Guild, 77, IdOf(rong), "x", "Chào cả nhà", "Rồng", "Hanh"))));

        var expected = new ChatMsg(ChatType.Guild, kimi.Connection.Session.PublicPlayerId, IdOf(kimi), "", "Chào cả nhà", "Kimi", "");
        foreach (var member in (Player[])[hanh, rong, linh])
        {
            Assert.Equal(expected, (await member.ReceiveAsync(PcChatMsg.TryRead)).Message);
        }

        // The speaker's client has shown the line already.
        Assert.Empty(await ToldAsync(kimi, hanh, rong, linh, watcher, other));
    }

    [Fact]
    public async Task WhoeverIsInNoGuildIsToldItsLineReachedNoOne()
    {
        var (services, _, guilds) = Services();
        await using var kimi = await ArriveAsync(services, ChannelId, "Kimi");
        await using var rong = await ArriveAsync(services, OtherChannelId, "Rồng");
        await using var watcher = await InLobbyAsync(services, ChannelId, "Linh");
        await ShownAsync(services, guilds, kimi, rong);
        var unheard = new PcChatError(ChatError.Unknown);
        Assert.Equal([unheard], await SayAsync(services, watcher, "Có ai không?"));

        // Alone in its guild for now, a member's line is simply heard by no one.
        await AskAsync(services, rong, new PqQuitGuild(1, IdOf(rong)));
        await ToldAsync(kimi, rong);
        Assert.Empty(await SayAsync(services, kimi, "Một mình"));
        Assert.Equal([unheard], await SayAsync(services, rong, "Tạm biệt"));
        Assert.Empty(await ToldAsync(kimi, rong, watcher));

        await AskAsync(services, kimi, new PqQuitGuild(3, IdOf(kimi)));
        Assert.Equal([unheard], await SayAsync(services, kimi, "Hết rồi"));
    }

    [Fact]
    public async Task ANewMemberHearsAtOnceAndAnExpelledOneNoLonger()
    {
        var (services, _, guilds) = Services();
        await using var kimi = await ArriveAsync(services, ChannelId, "Kimi");
        await using var rong = await InLobbyAsync(services, OtherChannelId, "Rồng");
        var guildId = await ShownAsync(services, guilds, kimi);
        await AskAsync(services, kimi, new PqInvitingGuild("Rồng", guildId));
        await AskAsync(services, rong, new PaInvitingGuild(guildId, true));
        await ToldAsync(kimi, rong);

        await SayAsync(services, kimi, "Mừng bạn");
        await SayAsync(services, rong, "Cảm ơn");
        Assert.Equal(["Guild Kimi: Mừng bạn"], await ToldAsync(rong));
        Assert.Equal(["Guild Rồng: Cảm ơn"], await ToldAsync(kimi));

        await AskAsync(services, kimi, new PqQuitGuild(1, IdOf(rong)));
        await ToldAsync(kimi, rong);
        await SayAsync(services, kimi, "Bí mật");
        Assert.Empty(await ToldAsync(rong));
    }

    [Fact]
    public async Task OnlyALineTheClientCouldTypeOnItsMessengerIsPassedOn()
    {
        var (services, _, guilds) = Services();
        await using var kimi = await ArriveAsync(services, ChannelId, "Kimi");
        await using var rong = await ArriveAsync(services, ChannelId, "Rồng");
        await ShownAsync(services, guilds, kimi, rong);

        foreach (var text in (string[])["", "   ", new string('x', ChatMsg.MaximumTextLength + 1)])
        {
            Assert.Empty(await SayAsync(services, kimi, text));
        }

        // The game connection carries every other kind of line, but never this one.
        await kimi.SendAsync(GuildLine("Nhầm đường"));
        Assert.Empty(await ToldAsync(kimi, rong));

        // A messenger speaks for the character it was opened for, or for none.
        Assert.Empty(await OnMessengerAsync(services, kimi, GuildLine("Tôi là Rồng"), IdOf(rong)));
        Assert.Empty(await ToldAsync(kimi, rong));

        var longest = new string('x', ChatMsg.MaximumTextLength);
        Assert.Empty(await SayAsync(services, kimi, longest));
        Assert.Equal([$"Guild Kimi: {longest}"], await ToldAsync(rong));
    }

    private static PcChatMsg GuildLine(string text) => new(new ChatMsg(ChatType.Guild, 0, 0, string.Empty, text, string.Empty, string.Empty));

    private static Task<IReadOnlyList<IPacket>> SayAsync(SessionServices services, Player player, string text) =>
        OnMessengerAsync(services, player, GuildLine(text));
}
