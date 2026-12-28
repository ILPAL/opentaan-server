using OpenTaan.GameServer.Accounts;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Friends;
using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol.Characters;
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

    [Fact]
    public async Task HidingShowsEveryCharacterOfTheLoginOfflineToItsFriendsUntilItIsShownAgain()
    {
        var (services, friends) = ServicesWithFriends();
        await using var owner = await ArriveAsync(services, 1, "Kimi");
        await using var third = await ArriveAsync(services, 2, "Hoang");
        await using var hider = await ArriveAsync(services, 3, "Rồng", "Linh");
        var (firstId, secondId) = (hider.CharacterIds[0], hider.CharacterIds[1]);
        await BefriendAsync(friends, owner.Characters[0], hider.Characters[0]);
        await BefriendAsync(friends, third.Characters[0], hider.Characters[1]);
        await EnterWithFriendsAsync(hider);
        await EnterWithFriendsAsync(owner);
        Assert.Equal(new PcFriendState(Assert.Single(owner.CharacterIds), true, "Lobby"), await hider.ReceiveAsync(PcFriendState.TryRead));
        Assert.Contains(await EnterWithFriendsAsync(third), row => row.CharacterId == secondId && row.IsOnline);

        services.Friends.ChangeState(hider.Connection.Session, firstId, hide: true);
        Assert.Equal(new PrMyStateChange(true), await hider.ReceiveAsync(PrMyStateChange.TryRead));
        Assert.Equal(new PcFriendState(firstId, false, string.Empty), await owner.ReceiveAsync(PcFriendState.TryRead));
        Assert.Equal(new PcFriendState(secondId, false, string.Empty), await third.ReceiveAsync(PcFriendState.TryRead));

        // Asked again, it is answered again, and its friends already see it offline.
        services.Friends.ChangeState(hider.Connection.Session, firstId, hide: true);
        Assert.Equal(new PrMyStateChange(true), await hider.ReceiveAsync(PrMyStateChange.TryRead));

        await CreatedAsync(hider);
        await hider.SendAsync(new PqLobbyLeave());
        await hider.ReceiveAsync(PrLobbyLeave.TryRead);
        await QuietAsync(owner, third);

        services.Friends.ChangeState(hider.Connection.Session, firstId, hide: false);
        Assert.Equal(new PrMyStateChange(false), await hider.ReceiveAsync(PrMyStateChange.TryRead));
        Assert.Equal(new PcFriendState(firstId, true, "Room"), await owner.ReceiveAsync(PcFriendState.TryRead));
        Assert.Equal(new PcFriendState(secondId, true, "Room"), await third.ReceiveAsync(PcFriendState.TryRead));
        await QuietAsync(owner, third, hider);
    }

    [Fact]
    public async Task AHiddenPlayerIsListedOfflineAndIsToldItIsStillHiddenWheneverItsOwnListStartsOver()
    {
        var (services, friends) = ServicesWithFriends();
        await using var owner = await ArriveAsync(services, 1, "Kimi");
        await using var hider = await ArriveAsync(services, 2, "Rồng");
        await BefriendAsync(friends, owner, hider);
        await EnterWithFriendsAsync(hider);

        services.Friends.ChangeState(hider.Connection.Session, Assert.Single(hider.CharacterIds), hide: true);
        Assert.Equal(new PrMyStateChange(true), await hider.ReceiveAsync(PrMyStateChange.TryRead));

        var row = Assert.Single(await EnterWithFriendsAsync(owner));
        Assert.False(row.IsOnline);
        Assert.Empty(row.Location);
        Assert.Equal(new PcFriendState(Assert.Single(owner.CharacterIds), true, "Lobby"), await hider.ReceiveAsync(PcFriendState.TryRead));

        // The client shows its player as visible whenever its list starts over.
        Assert.True(Assert.Single(await EnterWithFriendsAsync(hider, hidden: true)).IsOnline);
        await QuietAsync(owner, hider);
    }

    [Fact]
    public async Task AHiddenPlayerWhoLeavesTellsItsFriendsNothingMore()
    {
        var (services, friends) = ServicesWithFriends();
        await using var owner = await ArriveAsync(services, 1, "Kimi");
        await using var hider = await ArriveAsync(services, 2, "Rồng");
        var hiderId = Assert.Single(hider.CharacterIds);
        await BefriendAsync(friends, owner, hider);
        await EnterWithFriendsAsync(hider);
        await EnterWithFriendsAsync(owner);
        await hider.ReceiveAsync(PcFriendState.TryRead);

        // Only the login showing that character's list can hide it.
        services.Friends.ChangeState(owner.Connection.Session, hiderId, hide: true);
        await QuietAsync(owner, hider);

        services.Friends.ChangeState(hider.Connection.Session, hiderId, hide: true);
        Assert.Equal(new PrMyStateChange(true), await hider.ReceiveAsync(PrMyStateChange.TryRead));
        Assert.Equal(new PcFriendState(hiderId, false, string.Empty), await owner.ReceiveAsync(PcFriendState.TryRead));

        await hider.DisposeAsync();
        await hider.Connection.ClosedReason();
        await QuietAsync(owner);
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

    private static Task BefriendAsync(IFriendStore friends, Player requester, Player recipient) =>
        BefriendAsync(friends, Assert.Single(requester.Characters), Assert.Single(recipient.Characters));

    private static async Task BefriendAsync(IFriendStore friends, CharacterInfo source, CharacterInfo target)
    {
        Assert.Equal(FriendOutcome.Requested, (await friends.RequestAsync(source.CharacterId, target.Name, Cancel)).Outcome);
        Assert.Equal(FriendOutcome.Confirmed, (await friends.AdmitAsync(target.CharacterId, source.CharacterId, source.Name, true, Cancel)).Outcome);
    }

    private static async Task<IReadOnlyList<FriendInfo>> EnterWithFriendsAsync(Player player, bool hidden = false)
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

        if (hidden)
        {
            Assert.Equal(new PrMyStateChange(true), await player.ReceiveAsync(PrMyStateChange.TryRead));
        }

        if (!player.ToldOfGuild)
        {
            await Playing.ReceiveNoGuildAsync(player.Client, player.CharacterIds[0]);
            player.ToldOfGuild = true;
        }

        return friends;
    }
}
