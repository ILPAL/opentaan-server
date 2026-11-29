using OpenTaan.GameServer.Accounts;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Friends;
using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol.Friends;
using OpenTaan.Protocol.Lobby;
using static OpenTaan.Tests.GameServer.Playing;

namespace OpenTaan.Tests.GameServer;

/// <summary>What the game connection tells the stock client's friend list.</summary>
public sealed class FriendPresenceFlowTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task LobbyEntryInitializesTheListOfStoredFriendsWithAnOfflineRow()
    {
        var (services, friends) = ServicesWithFriends();
        await using var owner = await ArriveAsync(services, 1, "Kimi");
        await using var other = await ArriveAsync(services, 2, "Rồng");
        var ownerId = Assert.Single(owner.CharacterIds);
        var otherCharacter = Assert.Single(other.Characters);
        await BefriendAsync(friends, owner, other);
        var stored = Assert.Single(await friends.ListAsync(ownerId, Cancel));

        await other.DisposeAsync();
        await other.Connection.ClosedReason();

        var row = Assert.Single(await EnterWithFriendsAsync(owner));

        Assert.NotEqual(0u, row.FriendRecordId);
        Assert.Equal(stored.RecordId, row.FriendRecordId);
        Assert.Equal(otherCharacter.CharacterId, row.CharacterId);
        Assert.Equal(otherCharacter.Name, row.CharacterName);
        Assert.Equal((uint)otherCharacter.Level, row.Level);
        Assert.Equal(FriendStatus.Normal, row.Status);
        Assert.False(row.IsOnline);
        Assert.Empty(row.Location);
        Assert.Equal(row, Assert.Single(await EnterWithFriendsAsync(owner)));
        await QuietAsync(owner);
    }

    [Fact]
    public async Task AConfirmedFriendSeesLobbyRoomAndDisconnectWhileAPendingFriendGetsNoUpdates()
    {
        var (services, friends) = ServicesWithFriends();
        await using var owner = await ArriveAsync(services, 1, "Kimi");
        await using var other = await ArriveAsync(services, 2, "Rồng");
        await using var pending = await ArriveAsync(services, 3, "Linh");
        var ownerId = Assert.Single(owner.CharacterIds);
        var otherId = Assert.Single(other.CharacterIds);
        await BefriendAsync(friends, owner, other);
        Assert.Equal(FriendOutcome.Requested, (await friends.RequestAsync(Assert.Single(pending.CharacterIds), "Rồng", Cancel)).Outcome);

        var ownerRow = Assert.Single(await EnterWithFriendsAsync(owner));
        Assert.Equal(FriendStatus.Normal, ownerRow.Status);
        Assert.True(ownerRow.IsOnline);
        Assert.Equal("Server", ownerRow.Location);
        var pendingRow = Assert.Single(await EnterWithFriendsAsync(pending));
        Assert.Equal(FriendStatus.PendingOutgoing, pendingRow.Status);

        var otherRows = await EnterWithFriendsAsync(other);
        Assert.Contains(otherRows, row => row.CharacterId == ownerId && row.IsOnline && row.Location == "Lobby");
        Assert.Equal(new PcFriendState(otherId, true, "Lobby"), await owner.ReceiveAsync<PcFriendState>(PcFriendState.TryRead));

        await CreatedAsync(other);
        Assert.Equal(new PcFriendState(otherId, true, "Room"), await owner.ReceiveAsync<PcFriendState>(PcFriendState.TryRead));

        // The stock client tells the lobby it has left after the room's initialization.
        await other.SendAsync(new PqLobbyLeave());
        await other.ReceiveAsync<PrLobbyLeave>(PrLobbyLeave.TryRead);
        await QuietAsync(owner, pending);

        await other.DisposeAsync();
        await other.Connection.ClosedReason();

        Assert.Equal(new PcFriendState(otherId, false, string.Empty), await owner.ReceiveAsync<PcFriendState>(PcFriendState.TryRead));
        await QuietAsync(owner, pending);
    }

    private static (SessionServices Services, IFriendStore Friends) ServicesWithFriends()
    {
        var characters = new InMemoryCharacterStore();
        var friends = new InMemoryFriendStore(characters);
        var services = SessionHarness.Services(
            requireRegistration: false,
            store: new InMemoryAccountStore(0),
            characterStore: characters,
            friendStore: friends);
        return (services, friends);
    }

    private static async Task BefriendAsync(IFriendStore friends, Player requester, Player recipient)
    {
        var source = Assert.Single(requester.Characters);
        var target = Assert.Single(recipient.Characters);
        Assert.Equal(FriendOutcome.Requested, (await friends.RequestAsync(source.CharacterId, target.Name, Cancel)).Outcome);
        Assert.Equal(FriendOutcome.Confirmed, (await friends.AdmitAsync(target.CharacterId, source.CharacterId, source.Name, true, Cancel)).Outcome);
    }

    private static async Task<IReadOnlyList<FriendInfo>> EnterWithFriendsAsync(Player player)
    {
        await player.SendAsync(new PqLobbyEnter(FromChannelMove: 0, ArenaTeamMode: 0xFF, ArenaTeamKey: 0xFFFFFFFF));
        Assert.Equal(LobbyEnterResult.Entered, (await player.ReceiveAsync<PrLobbyEnter>(PrLobbyEnter.TryRead)).Result);
        await player.ReceiveAsync<PcLobbyInitRoomList>(PcLobbyInitRoomList.TryRead);
        await player.ReceiveAsync<PcLobbyInitUserList>(PcLobbyInitUserList.TryRead);
        await player.ReceiveAsync<PcFriendFirst>(PcFriendFirst.TryRead);
        var friends = (await player.ReceiveAsync<PcFriendList>(PcFriendList.TryRead)).Friends;
        foreach (var row in friends.Where(row => row.IsOnline && row.Status is FriendStatus.Normal or FriendStatus.Blocked))
        {
            Assert.Equal(new PcFriendState(row.CharacterId, true, row.Location), await player.ReceiveAsync<PcFriendState>(PcFriendState.TryRead));
        }

        return friends;
    }
}
