using Microsoft.Extensions.Options;
using OpenTaan.GameServer;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Guilds;
using OpenTaan.Protocol.Agents;
using OpenTaan.Protocol.Characters;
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

        // Its profile shows the guild with its place, and everyone else's none.
        await otherMessenger.SendAsync(new PqUserInfo(founderLogin.CharacterId));
        var shown = await other.ReceiveAsync(PrUserInfo.TryRead);
        Assert.Equal(("RồngVàng", 1u, "RồngVàng"), (shown.GuildName, shown.GuildPlace, shown.Character!.GuildName));
        await messenger.SendAsync(new PqUserInfo(otherLogin.CharacterId));
        var without = await founder.ReceiveAsync(PrUserInfo.TryRead);
        Assert.Equal(("", 0u, ""), (without.GuildName, without.GuildPlace, without.Character!.GuildName));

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

    /// <summary>A guild store whose next founding fails, as with its database down.</summary>
    private sealed class FailingGuildStore(IGuildStore store) : IGuildStore
    {
        public bool FailNext { get; set; }

        public ValueTask<Guild?> FindByMemberAsync(uint characterId, CancellationToken cancellationToken) =>
            store.FindByMemberAsync(characterId, cancellationToken);

        public ValueTask<GuildFounding> FoundAsync(uint characterId, string name, CancellationToken cancellationToken)
        {
            var fails = FailNext;
            FailNext = false;
            return fails ? throw new IOException("The guilds cannot be reached.") : store.FoundAsync(characterId, name, cancellationToken);
        }

        public ValueTask<GuildChange> JoinAsync(uint guildId, uint characterId, CancellationToken cancellationToken) =>
            store.JoinAsync(guildId, characterId, cancellationToken);

        public ValueTask<GuildChange> LeaveAsync(uint characterId, CancellationToken cancellationToken) => store.LeaveAsync(characterId, cancellationToken);

        public ValueTask<GuildChange> ExpelAsync(uint actorId, uint targetId, CancellationToken cancellationToken) =>
            store.ExpelAsync(actorId, targetId, cancellationToken);

        public ValueTask<GuildChange> ChangeGradeAsync(uint actorId, uint targetId, bool promote, CancellationToken cancellationToken) =>
            store.ChangeGradeAsync(actorId, targetId, promote, cancellationToken);

        public ValueTask<GuildChange> HandOverAsync(uint actorId, uint targetId, CancellationToken cancellationToken) =>
            store.HandOverAsync(actorId, targetId, cancellationToken);

        public ValueTask<GuildChange> SetNoticeAsync(uint actorId, string notice, CancellationToken cancellationToken) =>
            store.SetNoticeAsync(actorId, notice, cancellationToken);
    }
}
