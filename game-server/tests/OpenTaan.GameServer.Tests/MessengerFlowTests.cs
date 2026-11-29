using OpenTaan.GameServer;
using OpenTaan.Protocol;
using OpenTaan.Protocol.Accounts;
using OpenTaan.Protocol.Agents;
using OpenTaan.Protocol.Characters;
using OpenTaan.Protocol.Friends;
using OpenTaan.Protocol.Lobby;

namespace OpenTaan.Tests.GameServer;

public sealed partial class GameListenerTests
{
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

    private static async Task<PqLoginAgent> EnterMessengerLobbyAsync(LoopbackClient client, string name, bool createCharacter = true)
    {
        await client.SendAsync(new PqUserLogin(
            [new LoginAccountInfo($"{name}@example.test", new Secret("digest"), 0, string.Empty)],
            new ConnectionAddress(0, 0), 0));
        var login = Assert.IsType<PrUserLoginSucceeded>(await client.ReceiveAsync(PrUserLogin.TryRead));
        var character = createCharacter
            ? await CreateMessengerCharacterAsync(client, name)
            : Assert.Single(Assert.Single(login.Catalogs).Characters);
        await client.SendAsync(new PqSelectCharacter([character.CharacterId]));
        await client.ReceiveAsync(PrSelectCharacter.TryRead);

        await client.SendAsync(new PqLobbyEnter(0, 0xFF, 0xFFFFFFFF));
        Assert.Equal(LobbyEnterResult.Entered, (await client.ReceiveAsync(PrLobbyEnter.TryRead)).Result);
        await client.ReceiveAsync(PcLobbyInitRoomList.TryRead);
        await client.ReceiveAsync(PcLobbyInitUserList.TryRead);
        var entry = Assert.Single((await client.ReceiveAsync(PcGameAgentList.TryRead)).Entries);
        Assert.Equal("messenger", entry.Name);
        Assert.Equal(0x0100007Fu, entry.ServerAddress.Address);
        Assert.NotEqual(0, entry.ServerAddress.Port);
        await client.ReceiveAsync(PcFriendFirst.TryRead);
        await client.ReceiveAsync(PcFriendList.TryRead);

        return new PqLoginAgent(Assert.Single(login.Accounts).AccountId, character.CharacterId, login.LocalPlayerId, entry.ServerAddress with { Port = 0 });
    }

    private static async Task<CharacterInfo> CreateMessengerCharacterAsync(LoopbackClient client, string name)
    {
        await client.SendAsync(new PqNewCharacter(0, name, new AppearanceSlot[AppearanceSlot.Count]));
        return Assert.Single((await client.ReceiveAsync(PrNewCharacter.TryRead)).Catalog!.Characters);
    }
}
