using Microsoft.Extensions.Options;
using OpenTaan.GameServer;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Guilds;
using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol;
using OpenTaan.Protocol.Agents;
using OpenTaan.Protocol.Characters;
using OpenTaan.Protocol.Chat;
using OpenTaan.Protocol.Guilds;
using OpenTaan.Protocol.Lobby;

namespace OpenTaan.Tests.GameServer;

public sealed partial class GameListenerTests
{
    [Fact]
    public async Task FoundingAGuildShowsItTakesTheGoldAndNamesItToEveryoneWhoSeesTheFounder()
    {
        var (server, guilds) = await StartGuildServerAsync(gold: 5000);
        await using var _ = server;
        await using var founder = await server.ConnectAsync();
        await using var other = await server.ConnectAsync();
        var founderLogin = await EnterMessengerLobbyAsync(founder, "Linh");
        var otherLogin = await EnterMessengerLobbyAsync(other, "Hanh");
        await founder.ReceiveAsync(PcLobbyUpdateUserList.TryRead);
        await using var messenger = await BindMessengerAndReadMailAsync(server, founder, founderLogin);
        await using var otherMessenger = await BindMessengerAndReadMailAsync(server, other, otherLogin);

        await messenger.SendAsync(new PqMakeGuild("RồngVàng"));

        // The guild first, whole, before anything that needs it, and the answer after it.
        var guild = (await founder.ReceiveAsync(PcUpdateGuild.TryRead)).Guild;
        Assert.Equal(("RồngVàng", "", founderLogin.CharacterId), (guild.Name, guild.Notice, guild.MasterCharacterId));
        Assert.Equal(new GuildMember(founderLogin.CharacterId, 3, "Linh", 1), Assert.Single(guild.Members));
        Assert.Equal(new PcUpdateGuildRank(1, 0), await founder.ReceiveAsync(PcUpdateGuildRank.TryRead));
        Assert.Equal(new PcNotifyConnect([new OnlineGuildMember(founderLogin.CharacterId, "Lobby")]), await founder.ReceiveAsync(PcNotifyConnect.TryRead));
        Assert.Equal(PcUpdateMoney.GoldOf(0, 3000), await founder.ReceiveAsync(PcUpdateMoney.TryRead));
        Assert.Equal(new PrMakeGuild(MakeGuildResult.Made), await founder.ReceiveAsync(PrMakeGuild.TryRead));
        foreach (var client in (LoopbackClient[])[founder, other])
        {
            Assert.Equal([founderLogin.CharacterId], (await client.ReceiveAsync(PcLobbyUpdateUserList.TryRead)).RemovedCharacterIds);
            Assert.Equal("RồngVàng", Assert.Single((await client.ReceiveAsync(PcLobbyUpdateUserList.TryRead)).Characters).GuildName);
        }

        // Its profile names the guild, and everyone else's none. The line for a team stays empty.
        await otherMessenger.SendAsync(new PqUserInfo(founderLogin.CharacterId));
        var shown = await other.ReceiveAsync(PrUserInfo.TryRead);
        Assert.Equal(("RồngVàng", "", 0u), (shown.Character!.GuildName, shown.TeamName, shown.TeamScore));
        await messenger.SendAsync(new PqUserInfo(otherLogin.CharacterId));
        var without = await founder.ReceiveAsync(PrUserInfo.TryRead);
        Assert.Equal(("", "", 0u), (without.Character!.GuildName, without.TeamName, without.TeamScore));

        // A second guild, or one of the name another has, is answered so and costs nothing.
        await messenger.SendAsync(new PqMakeGuild("Khác"));
        Assert.Equal(new PrMakeGuild(MakeGuildResult.AlreadyInGuild), await founder.ReceiveAsync(PrMakeGuild.TryRead));
        await otherMessenger.SendAsync(new PqMakeGuild("rồngvàng"));
        Assert.Equal(new PrMakeGuild(MakeGuildResult.NameTaken), await other.ReceiveAsync(PrMakeGuild.TryRead));
        await otherMessenger.SendAsync(new PqMakeGuild("Khác"));
        Assert.Equal(2u, await PlaceShownAsync(other));
        await CheckMessengerQuietAsync(messenger);
        await CheckMessengerQuietAsync(otherMessenger);
        Assert.Equal(1u, (await guilds.FindByMemberAsync(founderLogin.CharacterId, TestContext.Current.CancellationToken))!.Place);

        static async Task<uint> PlaceShownAsync(LoopbackClient client)
        {
            await client.ReceiveAsync(PcUpdateGuild.TryRead);
            return (await client.ReceiveAsync(PcUpdateGuildRank.TryRead)).Rank;
        }
    }

    [Theory]
    [InlineData("RồngVàng", 2, 5000u, MakeGuildResult.LevelTooLow)]
    [InlineData("RồngVàng", 1, 1999u, MakeGuildResult.NotEnoughGold)]
    [InlineData("Sao", 1, 5000u, MakeGuildResult.NameTaken)]
    public async Task ARefusedFoundingIsAnsweredWithItsReasonAlone(string name, ushort levelNeeded, uint gold, MakeGuildResult expected)
    {
        var (server, _) = await StartGuildServerAsync(gold, levelNeeded);
        await using var stopping = server;
        await using var game = await server.ConnectAsync();
        await using var messenger = await BindMessengerAndReadMailAsync(server, game, await EnterMessengerLobbyAsync(game, "Linh"));

        await messenger.SendAsync(new PqMakeGuild(name));

        Assert.Equal(new PrMakeGuild(expected), await game.ReceiveAsync(PrMakeGuild.TryRead));
        await CheckMessengerQuietAsync(messenger);
        await CheckGameConnectionQuietAsync(game);
    }

    [Fact]
    public async Task ARequestTheStoreFailsIsStillAnsweredAndTheNextOneWorks()
    {
        var characters = new InMemoryCharacterStore();
        var settings = SessionHarness.ShippedGuildOptions();
        (settings.MinimumLevel, settings.FoundingCost) = (1, 0);
        var store = new FailingGuildStore(new InMemoryGuildStore(characters, Options.Create(settings)));
        await using var server = await RunningServer.StartAsync(new GameServerOptions(), requireRegistration: false,
            characterStore: characters, guildStore: store, guildOptions: settings);
        await using var game = await server.ConnectAsync();
        await using var messenger = await BindMessengerAndReadMailAsync(server, game, await EnterMessengerLobbyAsync(game, "Linh"));

        store.FailNext = true;
        await messenger.SendAsync(new PqMakeGuild("RồngVàng"));
        Assert.Equal(new PrMakeGuild(MakeGuildResult.Failed), await game.ReceiveAsync(PrMakeGuild.TryRead));

        await messenger.SendAsync(new PqMakeGuild("RồngVàng"));
        await game.ReceiveAsync(PcUpdateGuild.TryRead);
        await CheckMessengerQuietAsync(messenger);
    }

    [Fact]
    public async Task AMemberInvitedOverTheMessengerIsSpokenToThereWithoutTheSpeakersLoginId()
    {
        var (server, _) = await StartGuildServerAsync(gold: 2000);
        await using var stopping = server;
        await using var founder = await server.ConnectAsync();
        await using var other = await server.ConnectAsync();
        var founderLogin = await EnterMessengerLobbyAsync(founder, "Linh");
        var otherLogin = await EnterMessengerLobbyAsync(other, "Hanh");
        await using var messenger = await BindMessengerAsync(server, founderLogin);
        await using var otherMessenger = await BindMessengerAsync(server, otherLogin);

        await messenger.SendAsync(new PqMakeGuild("RồngVàng"));
        var guildId = (await NextAsync(founder, PcUpdateGuild.TryRead)).Guild.GuildId;
        await messenger.SendAsync(new PqInvitingGuild("Hanh", guildId));
        Assert.Equal(new PcInvitingGuild(guildId, "Linh", "RồngVàng"), await NextAsync(other, PcInvitingGuild.TryRead));
        await otherMessenger.SendAsync(new PaInvitingGuild(guildId, true));
        Assert.Equal(new PcInvitedGuild(GuildInvitationResult.YouJoined), await NextAsync(other, PcInvitedGuild.TryRead));

        await messenger.SendAsync(new PcChatMsg(new ChatMsg(ChatType.Guild, founderLogin.PlayerId, founderLogin.CharacterId, "", "Mừng bạn", "Linh", "")));

        var line = (await NextAsync(other, PcChatMsg.TryRead)).Message;
        Assert.Equal((ChatType.Guild, "Linh", "Mừng bạn"), (line.Type, line.SenderName, line.Text));
        Assert.NotEqual(founderLogin.PlayerId, line.SenderPlayerId);
        await CheckMessengerQuietAsync(messenger);

        // The next packet of a kind, past the lobby's own.
        static async Task<TPacket> NextAsync<TPacket>(LoopbackClient client, PacketDecoder<TPacket> decode)
            where TPacket : class
        {
            while (true)
            {
                if (decode(await client.ReceiveBodyAsync()).Packet is { } packet)
                {
                    return packet;
                }
            }
        }
    }

    private static async Task<(RunningServer Server, IGuildStore Guilds)> StartGuildServerAsync(uint gold, ushort levelNeeded = 1)
    {
        var characters = new InMemoryCharacterStore();
        var settings = SessionHarness.ShippedGuildOptions();
        settings.MinimumLevel = levelNeeded;
        var guilds = new InMemoryGuildStore(characters, Options.Create(settings));
        var starting = SessionHarness.ShippedCharacterOptions();
        starting.Start.Gold = gold;
        return (await RunningServer.StartAsync(new GameServerOptions(), requireRegistration: false,
            characterStore: characters, guildStore: guilds, guildOptions: settings, characterOptions: starting), guilds);
    }
}
