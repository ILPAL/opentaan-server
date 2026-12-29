using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol;
using OpenTaan.Protocol.Friends;

namespace OpenTaan.Tests.GameServer;

/// <summary>Friend requests the handlers answer themselves.</summary>
public sealed class FriendHandlersTests
{
    [Fact]
    public async Task AFriendRequestForACharacterTheConnectionDoesNotShowIsAnsweredAsFailed()
    {
        var services = SessionHarness.Services(requireRegistration: false);

        // Never logged in, so it shows no character's friend list.
        var session = new ClientSession(1, null, null, Stream.Null, services);
        var replies = new List<IPacket>();

        await services.FriendActions.AddAsync(session, 42, new PqAddFriend("Hanh"), replies.Add, TestContext.Current.CancellationToken);

        Assert.Equal(new PrAddFriend(AddFriendResult.Failed, FriendInfo.Empty), Assert.Single(replies));
    }
}
