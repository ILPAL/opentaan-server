using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OpenTaan.GameServer;
using OpenTaan.GameServer.Channels;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Friends;
using OpenTaan.GameServer.Guilds;
using OpenTaan.GameServer.Rankings;
using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol.Characters;

namespace OpenTaan.Tests.GameServer;

/// <summary>The listener, on a real port chosen by the system.</summary>
public sealed partial class GameListenerTests
{
    [Fact]
    public async Task EveryConnectionGetsItsOwnSessionAndHandshake()
    {
        await using var server = await RunningServer.StartAsync(new GameServerOptions());

        await using var first = await server.ConnectAsync();
        await using var second = await server.ConnectAsync();

        Assert.NotEqual(first.Greeting, second.Greeting);

        await second.SendAsync(new PqExistCharacter("Somebody"));
        await first.SendAsync(new PqExistCharacter("Somebody"));
        await first.ReceiveAsync<PrExistCharacter>(PrExistCharacter.TryRead);
        await second.ReceiveAsync<PrExistCharacter>(PrExistCharacter.TryRead);
    }

    [Fact]
    public async Task AConnectionPastTheLimitForItsAddressIsClosedWithoutAGreeting()
    {
        await using var server = await RunningServer.StartAsync(new GameServerOptions { MaxConnectionsPerAddress = 1 });

        await using var admitted = await server.ConnectAsync();
        using var refused = await server.ConnectSocketAsync();

        var buffer = new byte[16];
        var received = await refused.ReceiveAsync(buffer.AsMemory(), SocketFlags.None, TestContext.Current.CancellationToken)
            .AsTask().WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal(0, received);
    }

    [Fact]
    public async Task StoppingTheServerClosesOpenConnections()
    {
        var server = await RunningServer.StartAsync(new GameServerOptions());
        await using var client = await server.ConnectAsync();

        await server.DisposeAsync();

        Assert.True(await client.IsClosedByServerAsync());
    }

    private sealed class RunningServer : IAsyncDisposable
    {
        private readonly GameListener _listener;
        private readonly IPEndPoint _endPoint;

        private RunningServer(GameListener listener, SessionServices services, IPEndPoint endPoint)
        {
            _listener = listener;
            Services = services;
            _endPoint = endPoint;
        }

        /// <summary>What the server's sessions share.</summary>
        public SessionServices Services { get; }

        public static async Task<RunningServer> StartAsync(
            GameServerOptions options,
            bool requireRegistration = true,
            IPAddress? bindAddress = null,
            ChannelOptions? channelOptions = null,
            Func<IPAddress>? detectAddress = null,
            IFriendStore? friendStore = null,
            ICharacterStore? characterStore = null,
            IGuildStore? guildStore = null,
            GuildOptions? guildOptions = null,
            CharacterOptions? characterOptions = null,
            IRankingStore? rankingStore = null)
        {
            options.BindAddress = (bindAddress ?? IPAddress.Loopback).ToString();
            options.Port = 0;

            var services = SessionHarness.Services(
                options: options,
                requireRegistration: requireRegistration,
                channelOptions: channelOptions,
                detectAddress: detectAddress,
                friendStore: friendStore,
                characterStore: characterStore,
                guildStore: guildStore,
                guildOptions: guildOptions,
                characterOptions: characterOptions,
                rankingStore: rankingStore);
            var listener = new GameListener(Options.Create(options), services, NullLogger<GameListener>.Instance);

            await listener.StartAsync(CancellationToken.None);
            var bound = await listener.BoundEndPoint.WaitAsync(TimeSpan.FromSeconds(10));

            // Bound to the loopback address or to every address, the listener answers there.
            return new RunningServer(listener, services, new IPEndPoint(IPAddress.Loopback, bound.Port));
        }

        public async Task<Socket> ConnectSocketAsync()
        {
            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            await socket.ConnectAsync(_endPoint);
            return socket;
        }

        public async Task<LoopbackClient> ConnectAsync() =>
            await LoopbackClient.AttachAsync(await ConnectSocketAsync());

        public async Task<LoopbackClient> ConnectMessengerAsync() =>
            LoopbackClient.AttachPlaintext(await ConnectSocketAsync());

        public async ValueTask DisposeAsync()
        {
            await _listener.StopAsync(CancellationToken.None);
            _listener.Dispose();
        }
    }
}
