using System.Net;
using OpenTaan.GameServer;
using OpenTaan.Protocol;
using OpenTaan.Protocol.Accounts;
using OpenTaan.Protocol.Agents;
using OpenTaan.Protocol.Channels;
using OpenTaan.Protocol.Characters;
using OpenTaan.Protocol.Chat;
using OpenTaan.Protocol.Friends;
using OpenTaan.Protocol.Lobby;

namespace OpenTaan.Tests.GameServer;

public sealed partial class GameListenerTests
{
    // 127.0.0.1, its bytes in network order read as a little-endian value, as the client carries it.
    private const uint Loopback = 0x0100007F;

    [Fact]
    public async Task WithNoAddressConfiguredTheMessengerIsOfferedWhereTheGameConnectionArrived()
    {
        // Bound to every address, the server works out one that no client here can reach
        // (TEST-NET-2), as a host's LAN address is for a player who reached it over a VPN.
        // The client is told the address it dialed instead, which it can reach again.
        await using var server = await RunningServer.StartAsync(
            new GameServerOptions(),
            requireRegistration: false,
            bindAddress: IPAddress.Any,
            detectAddress: () => IPAddress.Parse("198.51.100.20"));
        await using var game = await server.ConnectAsync();
        var login = await EnterMessengerLobbyAsync(game, "Linh");

        await using var messenger = await BindMessengerAsync(server, login);
        await messenger.SendAsync(new PqAddFriend("Linh"));
        Assert.Equal(AddFriendResult.SelfAdd, (await messenger.ReceiveAsync(PrAddFriend.TryRead)).Result);
    }

    [Fact]
    public async Task AConfiguredPublicAddressIsWhereEveryClientIsToldTheMessengerIs()
    {
        // Behind a router or in a container the address the outside reaches is on no
        // interface here, so a configured one stands, whatever address a connection arrived at.
        var channels = SessionHarness.ShippedChannelOptions();
        channels.Server.PublicAddress = "203.0.113.7";
        channels.Server.PublicPort = 2190;
        await using var server = await RunningServer.StartAsync(new GameServerOptions(), requireRegistration: false, channelOptions: channels);
        await using var game = await server.ConnectAsync();

        // 203 = 0xCB, 0 = 0x00, 113 = 0x71, 7 = 0x07: the first byte is the lowest.
        await EnterMessengerLobbyAsync(game, "Linh", messengerAt: new ConnectionAddress(0x077100CB, 2190));
    }

    [Fact]
    public async Task MessengerFromTheSameAddressOnlyBindsTheNamedGameLogin()
    {
        await using var server = await RunningServer.StartAsync(new GameServerOptions(), requireRegistration: false);
        await using var first = await server.ConnectAsync();
        await EnterMessengerLobbyAsync(first, "Linh");
        // A second game client from the same address still gets the server-first handshake.
        await using var second = await server.ConnectAsync();
        var secondLogin = await EnterMessengerLobbyAsync(second, "Hanh");

        await using var refused = await server.ConnectMessengerAsync();
        await refused.SendAsync(secondLogin with { PlayerId = secondLogin.PlayerId ^ 1u });
        Assert.Equal(1, (await refused.ReceiveAsync(PrLoginAgent.TryRead)).StatusCode);
        Assert.True(await refused.IsClosedByServerAsync());

        await using var child = await server.ConnectMessengerAsync();
        await child.SendAsync(secondLogin);
        Assert.Equal(0, (await child.ReceiveAsync(PrLoginAgent.TryRead)).StatusCode);

        await using var duplicate = await server.ConnectMessengerAsync();
        await duplicate.SendAsync(secondLogin);
        Assert.Equal(1, (await duplicate.ReceiveAsync(PrLoginAgent.TryRead)).StatusCode);
        Assert.True(await duplicate.IsClosedByServerAsync());

        await second.DisposeAsync();
        Assert.True(await child.IsClosedByServerAsync());
    }

    [Fact]
    public async Task FriendsCanRequestAcceptBlockAndDeleteOverSeparateMessengerConnections()
    {
        await using var server = await RunningServer.StartAsync(new GameServerOptions(), requireRegistration: false);
        await using var first = await server.ConnectAsync();
        await using var second = await server.ConnectAsync();
        var firstLogin = await EnterMessengerLobbyAsync(first, "Linh");
        var secondLogin = await EnterMessengerLobbyAsync(second, "Hanh");
        await using var requester = await server.ConnectMessengerAsync();
        await requester.SendAsync(firstLogin);
        Assert.Equal(0, (await requester.ReceiveAsync(PrLoginAgent.TryRead)).StatusCode);

        // The incoming request survives until the target's messenger has attached.
        await requester.SendAsync(new PqAddFriend("Hanh"));
        var pending = await requester.ReceiveAsync(PrAddFriend.TryRead);
        Assert.Equal(AddFriendResult.Pending, pending.Result);
        Assert.Equal(secondLogin.CharacterId, pending.Friend.CharacterId);

        await using var target = await server.ConnectMessengerAsync();
        await target.SendAsync(secondLogin);
        Assert.Equal(0, (await target.ReceiveAsync(PrLoginAgent.TryRead)).StatusCode);
        Assert.Equal(new PqAdmitAddFriend(firstLogin.CharacterId, "Linh"), await target.ReceiveAsync(PqAdmitAddFriend.TryRead));

        await target.SendAsync(new PrAdmitAddFriend(true, firstLogin.CharacterId, "Linh"));
        var accepted = await requester.ReceiveAsync(PrAddFriend.TryRead);
        var reciprocated = await target.ReceiveAsync(PrAddFriend.TryRead);
        Assert.Equal(AddFriendResult.Success, accepted.Result);
        Assert.Equal(AddFriendResult.Success, reciprocated.Result);
        Assert.Equal(pending.Friend.FriendRecordId, accepted.Friend.FriendRecordId);
        Assert.Equal(new PcFriendState(secondLogin.CharacterId, true, "Lobby"), await requester.ReceiveAsync(PcFriendState.TryRead));
        Assert.Equal(new PcFriendState(firstLogin.CharacterId, true, "Lobby"), await target.ReceiveAsync(PcFriendState.TryRead));

        var recordId = reciprocated.Friend.FriendRecordId;
        await target.SendAsync(new PqBlockFriend(firstLogin.CharacterId, recordId, true));
        Assert.Equal(new PrBlockFriend(0, firstLogin.CharacterId, true), await target.ReceiveAsync(PrBlockFriend.TryRead));
        await target.SendAsync(new PqBlockFriend(firstLogin.CharacterId, recordId, false));
        Assert.Equal(new PrBlockFriend(0, firstLogin.CharacterId, false), await target.ReceiveAsync(PrBlockFriend.TryRead));

        await target.SendAsync(new PqDelFriend(firstLogin.CharacterId, recordId));
        Assert.Equal(new PrDelFriend(0, firstLogin.CharacterId, recordId), await target.ReceiveAsync(PrDelFriend.TryRead));
        Assert.Equal(new PrDelFriend(0, secondLogin.CharacterId, accepted.Friend.FriendRecordId), await requester.ReceiveAsync(PrDelFriend.TryRead));

        await requester.SendAsync(new PqAddFriend("Hanh"));
        Assert.Equal(AddFriendResult.Pending, (await requester.ReceiveAsync(PrAddFriend.TryRead)).Result);
        await target.ReceiveAsync(PqAdmitAddFriend.TryRead);
        await target.SendAsync(new PrAdmitAddFriend(false, firstLogin.CharacterId, "Linh"));
        Assert.Equal(AddFriendResult.Rejected, (await requester.ReceiveAsync(PrAddFriend.TryRead)).Result);
    }

    [Theory]
    [InlineData("Hanh")]
    [InlineData("Nhung")]
    public async Task AWhisperToEitherSelectedCharacterCrossesChannelsWithoutBroadcasting(string targetName)
    {
        await using var server = await RunningServer.StartAsync(new GameServerOptions(), requireRegistration: false);
        await using var senderGame = await server.ConnectAsync();
        await using var targetGame = await server.ConnectAsync();
        await using var otherGame = await server.ConnectAsync();
        var senderLogin = await EnterMessengerLobbyAsync(senderGame, "Linh");
        var targetLogin = await EnterMessengerLobbyAsync(targetGame, "Hanh", channelId: 2, secondaryName: "Nhung");
        var otherLogin = await EnterMessengerLobbyAsync(otherGame, "Phong", channelId: 3);
        await using var sender = await BindMessengerAsync(server, senderLogin);
        await using var target = await BindMessengerAsync(server, targetLogin);
        await using var other = await BindMessengerAsync(server, otherLogin);
        await CheckMessengerQuietAsync(target);

        const string text = "Bạn khỏe không?";
        await sender.SendAsync(new PcChatMsg(new ChatMsg(
            ChatType.WhisperTo, otherLogin.PlayerId, uint.MaxValue, "GM", text, "Phong", targetName.ToLowerInvariant())));

        var delivered = await target.ReceiveAsync(PcChatMsg.TryRead);
        Assert.NotEqual(senderLogin.PlayerId, delivered.Message.SenderPlayerId);
        Assert.Equal(new PcChatMsg(new ChatMsg(
            ChatType.WhisperFrom, delivered.Message.SenderPlayerId, senderLogin.CharacterId, string.Empty, text, "Linh", string.Empty)),
            delivered);
        Assert.Equal(new PcChatMsg(new ChatMsg(
            ChatType.WhisperTo, senderLogin.PlayerId, senderLogin.CharacterId, string.Empty, text, "Linh", targetName)),
            await sender.ReceiveAsync(PcChatMsg.TryRead));
        await CheckGameConnectionQuietAsync(senderGame);
        await CheckGameConnectionQuietAsync(targetGame);
        await CheckGameConnectionQuietAsync(otherGame);
        await CheckMessengerQuietAsync(sender);
        await CheckMessengerQuietAsync(target);
        await CheckMessengerQuietAsync(other);
    }

    [Fact]
    public async Task AWhisperUsesTheGameConnectionWhenTheTargetHasNoMessengerAndReportsAnOfflineTarget()
    {
        await using var server = await RunningServer.StartAsync(new GameServerOptions(), requireRegistration: false);
        await using var senderGame = await server.ConnectAsync();
        await using var targetGame = await server.ConnectAsync();
        var senderLogin = await EnterMessengerLobbyAsync(senderGame, "Linh");
        var targetLogin = await EnterMessengerLobbyAsync(targetGame, "Hanh", channelId: 2);
        await using var sender = await BindMessengerAsync(server, senderLogin);

        var sent = new ChatMsg(ChatType.WhisperTo, senderLogin.PlayerId, senderLogin.CharacterId,
            string.Empty, "Xin chào", "Linh", "Hanh");
        await senderGame.SendAsync(new PcChatMsg(sent));
        await CheckGameConnectionQuietAsync(senderGame);
        await CheckGameConnectionQuietAsync(targetGame);

        await sender.SendAsync(new PcChatMsg(sent));
        var delivered = await targetGame.ReceiveAsync(PcChatMsg.TryRead);
        Assert.NotEqual(senderLogin.PlayerId, delivered.Message.SenderPlayerId);
        Assert.Equal(
            new PcChatMsg(sent with
            {
                Type = ChatType.WhisperFrom,
                SenderPlayerId = delivered.Message.SenderPlayerId,
                WhisperTargetName = string.Empty,
            }),
            delivered);
        Assert.Equal(new PcChatMsg(sent), await sender.ReceiveAsync(PcChatMsg.TryRead));

        await using var target = await BindMessengerAsync(server, targetLogin);
        await targetGame.DisposeAsync();
        Assert.True(await target.IsClosedByServerAsync());
        await sender.SendAsync(new PcChatMsg(sent));
        Assert.Equal(new PcChatError(ChatError.NoSuchUser), await sender.ReceiveAsync(PcChatError.TryRead));

        var self = new PcChatMsg(sent with { WhisperTargetName = "Linh" });
        await sender.SendAsync(self);
        Assert.Equal(self, await sender.ReceiveAsync(PcChatMsg.TryRead));
        await CheckMessengerQuietAsync(sender);
    }

    private static async Task CheckGameConnectionQuietAsync(LoopbackClient client)
    {
        await client.SendAsync(new PqGetChannelList());
        await client.ReceiveAsync(PrGetChannelList.TryRead);
    }

    private static async Task CheckMessengerQuietAsync(LoopbackClient client)
    {
        await client.SendAsync(new PqBlockFriend(0, 0, false));
        await client.ReceiveAsync(PrBlockFriend.TryRead);
    }

    private static async Task<LoopbackClient> BindMessengerAsync(RunningServer server, PqLoginAgent login)
    {
        var client = await server.ConnectMessengerAsync();
        await client.SendAsync(login);
        Assert.Equal(0, (await client.ReceiveAsync(PrLoginAgent.TryRead)).StatusCode);
        return client;
    }

    /// <summary>
    /// Logs in, enters a lobby and returns the login the client's messenger sends, once the
    /// messenger is offered at <paramref name="messengerAt"/>: by default 127.0.0.1 at the
    /// port the game connection dialed, the address that connection reached.
    /// </summary>
    private static async Task<PqLoginAgent> EnterMessengerLobbyAsync(
        LoopbackClient client,
        string name,
        bool createCharacter = true,
        ushort channelId = 0,
        string? secondaryName = null,
        ConnectionAddress? messengerAt = null)
    {
        string[] names = secondaryName is null ? [name] : [name, secondaryName];
        await client.SendAsync(new PqUserLogin(
            [.. names.Select(characterName => new LoginAccountInfo($"{characterName}@example.test", new Secret("digest"), 0, string.Empty))],
            new ConnectionAddress(0, 0), 0));
        var login = Assert.IsType<PrUserLoginSucceeded>(await client.ReceiveAsync(PrUserLogin.TryRead));
        var characterIds = new uint[names.Length];
        for (var slot = 0; slot < names.Length; slot++)
        {
            var character = createCharacter
                ? await CreateMessengerCharacterAsync(client, (byte)slot, names[slot])
                : Assert.Single(login.Catalogs[slot].Characters);
            characterIds[slot] = character.CharacterId;
        }

        await client.SendAsync(new PqSelectCharacter(characterIds));
        await client.ReceiveAsync(PrSelectCharacter.TryRead);

        if (channelId != 0)
        {
            await client.SendAsync(new PqChannelMoveTo(false, channelId, 0, 0));
            Assert.Equal(ChannelMoveResult.Entered, (await client.ReceiveMoveAnswerAsync()).Answer.Result);
        }

        await client.SendAsync(new PqLobbyEnter(0, 0xFF, 0xFFFFFFFF));
        Assert.Equal(LobbyEnterResult.Entered, (await client.ReceiveAsync(PrLobbyEnter.TryRead)).Result);
        await client.ReceiveAsync(PcLobbyInitRoomList.TryRead);
        await client.ReceiveAsync(PcLobbyInitUserList.TryRead);
        var entry = Assert.Single((await client.ReceiveAsync(PcGameAgentList.TryRead)).Entries);
        Assert.Equal("messenger", entry.Name);
        Assert.Equal(messengerAt ?? new ConnectionAddress(Loopback, (ushort)client.ServerEndPoint.Port), entry.ServerAddress);
        await client.ReceiveAsync(PcFriendFirst.TryRead);
        await client.ReceiveAsync(PcFriendList.TryRead);

        return new PqLoginAgent(login.Accounts[0].AccountId, characterIds[0], login.LocalPlayerId, entry.ServerAddress with { Port = 0 });
    }

    private static async Task<CharacterInfo> CreateMessengerCharacterAsync(LoopbackClient client, byte slot, string name)
    {
        await client.SendAsync(new PqNewCharacter(slot, name, new AppearanceSlot[AppearanceSlot.Count]));
        return Assert.Single((await client.ReceiveAsync(PrNewCharacter.TryRead)).Catalog!.Characters);
    }
}
