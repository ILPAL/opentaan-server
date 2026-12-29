using System.Net;
using OpenTaan.GameServer;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Friends;
using OpenTaan.GameServer.Inventories;
using OpenTaan.GameServer.Messenger;
using OpenTaan.Protocol;
using OpenTaan.Protocol.Accounts;
using OpenTaan.Protocol.Agents;
using OpenTaan.Protocol.Channels;
using OpenTaan.Protocol.Characters;
using OpenTaan.Protocol.Chat;
using OpenTaan.Protocol.Connection;
using OpenTaan.Protocol.Friends;
using OpenTaan.Protocol.Items;
using OpenTaan.Protocol.Lobby;
using OpenTaan.Protocol.Mail;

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
        var refused = await requester.ReceiveAsync(PrAddFriend.TryRead);
        Assert.Equal((AddFriendResult.Failed, secondLogin.CharacterId, "Hanh"),
            (refused.Result, refused.Friend.CharacterId, refused.Friend.CharacterName));
    }

    [Fact]
    public async Task AFriendRequestThatAsksNobodyIsToldWhy()
    {
        await using var server = await RunningServer.StartAsync(new GameServerOptions(), requireRegistration: false);
        await using var first = await server.ConnectAsync();
        await using var second = await server.ConnectAsync();
        var firstLogin = await EnterMessengerLobbyAsync(first, "Linh");
        var secondLogin = await EnterMessengerLobbyAsync(second, "Hanh");
        await using var messenger = await BindMessengerAsync(server, firstLogin);

        // A name no character has, and one no character could have.
        await messenger.SendAsync(new PqAddFriend("Nobody"));
        Assert.Equal(new PrAddFriend(AddFriendResult.NoSuchCharacter, FriendInfo.Empty), await messenger.ReceiveAsync(PrAddFriend.TryRead));
        await messenger.SendAsync(new PqAddFriend(" "));
        Assert.Equal(new PrAddFriend(AddFriendResult.NoSuchCharacter, FriendInfo.Empty), await messenger.ReceiveAsync(PrAddFriend.TryRead));

        await using var other = await BindMessengerAsync(server, secondLogin);
        await messenger.SendAsync(new PqAddFriend("Hanh"));
        Assert.Equal(AddFriendResult.Pending, (await messenger.ReceiveAsync(PrAddFriend.TryRead)).Result);
        await other.ReceiveAsync(PqAdmitAddFriend.TryRead);
        await other.SendAsync(new PrAdmitAddFriend(true, firstLogin.CharacterId, "Linh"));
        Assert.Equal(AddFriendResult.Success, (await messenger.ReceiveAsync(PrAddFriend.TryRead)).Result);
        await messenger.ReceiveAsync(PcFriendState.TryRead);

        await messenger.SendAsync(new PqAddFriend("Hanh"));
        var known = await messenger.ReceiveAsync(PrAddFriend.TryRead);
        Assert.Equal((AddFriendResult.AlreadyFriends, "Hanh"), (known.Result, known.Friend.CharacterName));
    }

    [Fact]
    public async Task AStateChangeOverTheMessengerIsAnsweredOnTheGameConnectionAndHidesThePlayerFromFriends()
    {
        await using var server = await RunningServer.StartAsync(new GameServerOptions(), requireRegistration: false);
        await using var first = await server.ConnectAsync();
        await using var second = await server.ConnectAsync();
        // In two lobbies, so neither connection is told of the other's player.
        var firstLogin = await EnterMessengerLobbyAsync(first, "Linh");
        var secondLogin = await EnterMessengerLobbyAsync(second, "Hanh", channelId: 2);
        await using var requester = await BindMessengerAndReadMailAsync(server, first, firstLogin);
        await using var target = await BindMessengerAndReadMailAsync(server, second, secondLogin);
        await requester.SendAsync(new PqAddFriend("Hanh"));
        await requester.ReceiveAsync(PrAddFriend.TryRead);
        await target.ReceiveAsync(PqAdmitAddFriend.TryRead);
        await target.SendAsync(new PrAdmitAddFriend(true, firstLogin.CharacterId, "Linh"));
        await requester.ReceiveAsync(PrAddFriend.TryRead);
        await requester.ReceiveAsync(PcFriendState.TryRead);
        await target.ReceiveAsync(PrAddFriend.TryRead);
        await target.ReceiveAsync(PcFriendState.TryRead);

        // In order with the friend list the game connection carries, which shows the player as visible.
        await target.SendAsync(new PqMyStateChange(true));
        Assert.Equal(new PrMyStateChange(true), await second.ReceiveAsync(PrMyStateChange.TryRead));
        Assert.Equal(new PcFriendState(secondLogin.CharacterId, false, string.Empty), await first.ReceiveAsync(PcFriendState.TryRead));

        await target.SendAsync(new PqMyStateChange(false));
        Assert.Equal(new PrMyStateChange(false), await second.ReceiveAsync(PrMyStateChange.TryRead));
        Assert.Equal(new PcFriendState(secondLogin.CharacterId, true, "Lobby"), await first.ReceiveAsync(PcFriendState.TryRead));
        await CheckMessengerQuietAsync(target);
        await CheckGameConnectionQuietAsync(first);
        await CheckGameConnectionQuietAsync(second);
    }

    [Fact]
    public async Task TheMessengerDropsWhatItHasNoUseForAndKeepsWorking()
    {
        await using var server = await RunningServer.StartAsync(new GameServerOptions(), requireRegistration: false);
        await using var game = await server.ConnectAsync();
        await using var messenger = await BindMessengerAndReadMailAsync(server, game, await EnterMessengerLobbyAsync(game, "Linh"));

        // The client sends its keepalive and copies of game broadcasts here too: anything the
        // messenger has no route for, as for this request of the game connection's, is dropped.
        await messenger.SendBodyAsync(Encoded.UInt32(PqKeepAlive.RegistryId));
        await messenger.SendAsync(new PqGetChannelList());

        await CheckMessengerQuietAsync(messenger);
    }

    [Fact]
    public async Task ABodyTheMessengerCannotReadClosesOnlyTheMessenger()
    {
        await using var server = await RunningServer.StartAsync(new GameServerOptions(), requireRegistration: false);
        await using var game = await server.ConnectAsync();
        await using var messenger = await BindMessengerAndReadMailAsync(server, game, await EnterMessengerLobbyAsync(game, "Linh"));

        await messenger.SendBodyAsync((byte[])[.. Encoded.UInt32(PqMyStateChange.RegistryId), 2]);

        Assert.True(await messenger.IsClosedByServerAsync());
        await CheckGameConnectionQuietAsync(game);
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
        await using var sender = await BindMessengerAndReadMailAsync(server, senderGame, senderLogin);
        await using var target = await BindMessengerAndReadMailAsync(server, targetGame, targetLogin, slots: 2);
        await using var other = await BindMessengerAndReadMailAsync(server, otherGame, otherLogin);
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
    public async Task ARenamedCharacterIsWhisperedByItsNewNameAndWhispersByItButIsNoLongerFoundByItsOld()
    {
        var characters = new InMemoryCharacterStore();
        await using var server = await RunningServer.StartAsync(new GameServerOptions(), requireRegistration: false, characterStore: characters);
        await using var senderGame = await server.ConnectAsync();
        await using var targetGame = await server.ConnectAsync();
        var senderLogin = await EnterMessengerLobbyAsync(senderGame, "Linh");
        var targetLogin = await EnterMessengerLobbyAsync(targetGame, "Hanh", channelId: 2);
        await using var sender = await BindMessengerAndReadMailAsync(server, senderGame, senderLogin);
        await using var target = await BindMessengerAndReadMailAsync(server, targetGame, targetLogin);
        var card = Assert.Single((await characters.GrantAsync(
            targetLogin.CharacterId, [new(SessionHarness.RenameItemId, 1, null, null, 0, 0, 0)], DateTimeOffset.UtcNow, TestContext.Current.CancellationToken)).Items);

        await targetGame.SendAsync(new PqUseInventoryItem(
            0, card.ItemUid, SessionHarness.RenameItemId, InventoryTypeIds.Of(0, InventoryKind.Items), "Nhung"));
        await targetGame.ReceiveAsync(PcUpdateInventory.TryRead);
        await targetGame.ReceiveAsync(PcLobbyUpdateUserList.TryRead);
        await targetGame.ReceiveAsync(PcLobbyUpdateUserList.TryRead);
        Assert.Equal(UseItemResult.Used, (await targetGame.ReceiveAsync(PrUseInventoryItem.TryRead)).Result);

        await sender.SendAsync(new PcChatMsg(new ChatMsg(ChatType.WhisperTo, senderLogin.PlayerId, uint.MaxValue, "GM", "Chào", "Linh", "Hanh")));
        Assert.Equal(new PcChatError(ChatError.NoSuchUser), await sender.ReceiveAsync(PcChatError.TryRead));

        await sender.SendAsync(new PcChatMsg(new ChatMsg(ChatType.WhisperTo, senderLogin.PlayerId, uint.MaxValue, "GM", "Chào", "Linh", "nhung")));
        var delivered = await target.ReceiveAsync(PcChatMsg.TryRead);
        Assert.Equal((ChatType.WhisperFrom, "Linh"), (delivered.Message.Type, delivered.Message.SenderName));
        var echo = (await sender.ReceiveAsync(PcChatMsg.TryRead)).Message;
        Assert.Equal((ChatType.WhisperTo, "Nhung"), (echo.Type, echo.WhisperTargetName));

        await target.SendAsync(new PcChatMsg(new ChatMsg(ChatType.WhisperTo, targetLogin.PlayerId, uint.MaxValue, "GM", "Ừ", "Hanh", "Linh")));
        var answered = await sender.ReceiveAsync(PcChatMsg.TryRead);
        Assert.Equal((ChatType.WhisperFrom, targetLogin.CharacterId, "Nhung"),
            (answered.Message.Type, answered.Message.SenderCharacterId, answered.Message.SenderName));
        Assert.Equal("Nhung", (await target.ReceiveAsync(PcChatMsg.TryRead)).Message.SenderName);
        await CheckGameConnectionQuietAsync(senderGame);
        await CheckGameConnectionQuietAsync(targetGame);
        await CheckMessengerQuietAsync(sender);
        await CheckMessengerQuietAsync(target);
    }

    [Fact]
    public async Task AWhisperUsesTheGameConnectionWhenTheTargetHasNoMessengerAndReportsAnOfflineTarget()
    {
        await using var server = await RunningServer.StartAsync(new GameServerOptions(), requireRegistration: false);
        await using var senderGame = await server.ConnectAsync();
        await using var targetGame = await server.ConnectAsync();
        var senderLogin = await EnterMessengerLobbyAsync(senderGame, "Linh");
        var targetLogin = await EnterMessengerLobbyAsync(targetGame, "Hanh", channelId: 2);
        await using var sender = await BindMessengerAndReadMailAsync(server, senderGame, senderLogin);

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

        await using var target = await BindMessengerAndReadMailAsync(server, targetGame, targetLogin);
        await targetGame.DisposeAsync();
        Assert.True(await target.IsClosedByServerAsync());
        await sender.SendAsync(new PcChatMsg(sent));
        Assert.Equal(new PcChatError(ChatError.NoSuchUser), await sender.ReceiveAsync(PcChatError.TryRead));

        var self = new PcChatMsg(sent with { WhisperTargetName = "Linh" });
        await sender.SendAsync(self);
        Assert.Equal(self, await sender.ReceiveAsync(PcChatMsg.TryRead));
        await CheckMessengerQuietAsync(sender);
    }

    [Theory]
    [InlineData(MessengerBinding.NoGameConnection)]
    [InlineData(MessengerBinding.OtherCharacter)]
    [InlineData(MessengerBinding.WrongPlayerId)]
    [InlineData(MessengerBinding.OtherAddress)]
    public async Task AMessengerLoginThatMatchesNoGameConnectionIsRefusedForItsReason(MessengerBinding reason)
    {
        await using var server = await RunningServer.StartAsync(new GameServerOptions(), requireRegistration: false);
        await using var game = await server.ConnectAsync();
        var login = await EnterMessengerLobbyAsync(game, "Linh");
        var (sent, from) = reason switch
        {
            MessengerBinding.NoGameConnection => (login with { AccountId = login.AccountId + 1u }, IPAddress.Loopback),
            MessengerBinding.OtherCharacter => (login with { CharacterId = login.CharacterId + 1u }, IPAddress.Loopback),
            MessengerBinding.WrongPlayerId => (login with { PlayerId = login.PlayerId ^ 1u }, IPAddress.Loopback),
            _ => (login, IPAddress.Parse("198.51.100.9")),
        };
        using var messenger = NewMessengerConnection(server);

        Assert.Equal(reason, server.Services.Messenger.Bind(sent, from, messenger, out var refused));
        Assert.Null(refused);

        // A refusal leaves the game connection free for its own messenger.
        Assert.Equal(MessengerBinding.Bound, server.Services.Messenger.Bind(login, IPAddress.Loopback, messenger, out var primary));
        Assert.NotNull(primary);
    }

    [Fact]
    public async Task ASecondMessengerAndOneAfterTheServerStopsOfferingItAreRefusedForTheirReasons()
    {
        await using var server = await RunningServer.StartAsync(new GameServerOptions(), requireRegistration: false);
        await using var game = await server.ConnectAsync();
        var login = await EnterMessengerLobbyAsync(game, "Linh");
        using var first = NewMessengerConnection(server);
        using var second = NewMessengerConnection(server);

        Assert.Equal(MessengerBinding.Bound, server.Services.Messenger.Bind(login, IPAddress.Loopback, first, out _));
        Assert.Equal(MessengerBinding.AlreadyAttached, server.Services.Messenger.Bind(login, IPAddress.Loopback, second, out _));

        server.Services.Messenger.StopAdvertising();
        Assert.Equal(MessengerBinding.Closed, server.Services.Messenger.Bind(login, IPAddress.Loopback, second, out _));
    }

    [Fact]
    public async Task AFriendRequestTheStoreCannotKeepIsAnsweredAsFailedAndTheMessengerStaysOpen()
    {
        await using var server = await RunningServer.StartAsync(
            new GameServerOptions(), requireRegistration: false, friendStore: new UnchangeableFriendStore());
        await using var game = await server.ConnectAsync();
        await using var messenger = await BindMessengerAndReadMailAsync(server, game, await EnterMessengerLobbyAsync(game, "Linh"));

        // The client sends no other friend request until this one is answered.
        await messenger.SendAsync(new PqAddFriend("Hanh"));
        Assert.Equal(new PrAddFriend(AddFriendResult.Failed, FriendInfo.Empty), await messenger.ReceiveAsync(PrAddFriend.TryRead));
        await messenger.SendAsync(new PqAddFriend("Hanh"));
        Assert.Equal(AddFriendResult.Failed, (await messenger.ReceiveAsync(PrAddFriend.TryRead)).Result);
    }

    [Theory]
    [InlineData(nameof(PrAdmitAddFriend))]
    [InlineData(nameof(PqDelFriend))]
    [InlineData(nameof(PqBlockFriend))]
    public async Task AnyOtherFriendRequestTheStoreCannotKeepClosesOnlyTheMessenger(string request)
    {
        await using var server = await RunningServer.StartAsync(
            new GameServerOptions(), requireRegistration: false, friendStore: new UnchangeableFriendStore());
        await using var game = await server.ConnectAsync();
        await using var messenger = await BindMessengerAndReadMailAsync(server, game, await EnterMessengerLobbyAsync(game, "Linh"));

        // The client waits for no answer to these, and opens its messenger again within a minute.
        await messenger.SendAsync(request switch
        {
            nameof(PrAdmitAddFriend) => new PrAdmitAddFriend(true, 7, "Hanh"),
            nameof(PqDelFriend) => new PqDelFriend(7, 7),
            _ => new PqBlockFriend(7, 7, true),
        });

        Assert.True(await messenger.IsClosedByServerAsync());
        await CheckGameConnectionQuietAsync(game);
    }

    // Stands in for a messenger's socket, for a test that links logins through MessengerRoutes itself.
    private static MessengerConnection NewMessengerConnection(RunningServer server) =>
        new(Stream.Null, server.Services.Options, server.Services.Messenger, server.Services.FriendActions,
            server.Services.MessengerDispatcher, server.Services.Mail, server.Services.Logger);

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

    private static async Task<LoopbackClient> BindMessengerAndReadMailAsync(
        RunningServer server, LoopbackClient game, PqLoginAgent login, int slots = 1)
    {
        var messenger = await BindMessengerAsync(server, login);
        for (var slot = 0; slot < slots; slot++)
        {
            var inbox = await game.ReceiveAsync(PcUpdateMail.TryRead);
            Assert.Equal(slot, inbox.Slot);
            Assert.Empty(inbox.Letters);
        }

        return messenger;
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
        ConnectionAddress? messengerAt = null,
        bool hasGuild = false)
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
        if (!hasGuild)
        {
            await Playing.ReceiveNoGuildAsync(client, characterIds[0]);
        }

        return new PqLoginAgent(login.Accounts[0].AccountId, characterIds[0], login.LocalPlayerId, entry.ServerAddress with { Port = 0 });
    }

    /// <summary>A friend store that lists every friend list as empty and keeps no change, as with its database down.</summary>
    private sealed class UnchangeableFriendStore : IFriendStore
    {
        public ValueTask<IReadOnlyList<FriendRecord>> ListAsync(uint ownerCharacterId, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<FriendRecord>>([]);

        public ValueTask<FriendChange> RequestAsync(uint ownerCharacterId, string targetName, CancellationToken cancellationToken) =>
            Unavailable();

        public ValueTask<FriendChange> AdmitAsync(
            uint ownerCharacterId, uint requesterCharacterId, string requesterName, bool accept, CancellationToken cancellationToken) =>
            Unavailable();

        public ValueTask<FriendChange> DeleteAsync(
            uint ownerCharacterId, uint targetCharacterId, uint recordId, CancellationToken cancellationToken) =>
            Unavailable();

        public ValueTask<FriendChange> SetBlockedAsync(
            uint ownerCharacterId, uint targetCharacterId, uint recordId, bool blocked, CancellationToken cancellationToken) =>
            Unavailable();

        private static ValueTask<FriendChange> Unavailable() =>
            ValueTask.FromException<FriendChange>(new InvalidOperationException("The friend store keeps no change."));
    }

    private static async Task<CharacterInfo> CreateMessengerCharacterAsync(LoopbackClient client, byte slot, string name)
    {
        await client.SendAsync(new PqNewCharacter(slot, name, new AppearanceSlot[AppearanceSlot.Count]));
        return Assert.Single((await client.ReceiveAsync(PrNewCharacter.TryRead)).Catalog!.Characters);
    }
}
