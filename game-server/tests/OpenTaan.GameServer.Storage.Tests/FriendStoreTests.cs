using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Friends;
using OpenTaan.GameServer.Inventories;
using OpenTaan.GameServer.Storage;
using OpenTaan.Protocol.Accounts;
using OpenTaan.Protocol.Characters;

namespace OpenTaan.Tests.Storage;

/// <summary>Friend-list behavior shared by the in-memory store and PostgreSQL.</summary>
public abstract class FriendStoreTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    protected abstract Task<(ICharacterStore Characters, IFriendStore Friends)> NewStoresAsync();

    protected abstract Task GivenAccountsAsync(params uint[] accountIds);

    protected abstract IFriendStore Reopen(IFriendStore friends);

    [Fact]
    public async Task PendingRequestsSurviveReopeningAndConfirmWithTheSameRowIds()
    {
        var (characters, friends) = await NewStoresAsync();
        await GivenAccountsAsync(1001, 1002);
        var alice = await CreateAsync(characters, 1001, "Alice");
        var rong = await CreateAsync(characters, 1002, "Rồng");

        var requested = await friends.RequestAsync(alice, " rỒNG ", Cancel);
        Assert.Equal(FriendOutcome.Requested, requested.Outcome);
        Assert.Equal(rong, requested.Owner!.CharacterId);
        Assert.Equal("Rồng", requested.Owner.Name);
        Assert.Equal(FriendRelationship.PendingOutgoing, requested.Owner.Relationship);
        Assert.Equal(FriendRelationship.PendingIncoming, requested.Other!.Relationship);
        Assert.NotEqual(requested.Owner.RecordId, requested.Other.RecordId);

        friends = Reopen(friends);
        Assert.Equal(requested.Owner, Assert.Single(await friends.ListAsync(alice, Cancel)));
        Assert.Equal(requested.Other, Assert.Single(await friends.ListAsync(rong, Cancel)));
        var repeated = await friends.RequestAsync(alice, "Rồng", Cancel);
        Assert.Equal(FriendOutcome.AlreadyPending, repeated.Outcome);
        Assert.Equal(requested.Owner, repeated.Owner);

        Assert.Equal(FriendOutcome.Invalid, (await friends.AdmitAsync(rong, alice, "Wrong", true, Cancel)).Outcome);
        var confirmed = await friends.AdmitAsync(rong, alice, "aLICE", true, Cancel);
        Assert.Equal(FriendOutcome.Confirmed, confirmed.Outcome);
        Assert.Equal(requested.Other with { Relationship = FriendRelationship.Confirmed }, confirmed.Owner);
        Assert.Equal(requested.Owner with { Relationship = FriendRelationship.Confirmed }, confirmed.Other);
        Assert.Equal(FriendOutcome.AlreadyConfirmed, (await friends.AdmitAsync(rong, alice, "Alice", true, Cancel)).Outcome);
        Assert.Equal(FriendOutcome.AlreadyFriends, (await friends.RequestAsync(alice, "Rồng", Cancel)).Outcome);
    }

    [Fact]
    public async Task InverseRequestsRacingConfirmExactlyOneFriendship()
    {
        var (characters, friends) = await NewStoresAsync();
        await GivenAccountsAsync(1001, 1002);
        var alice = await CreateAsync(characters, 1001, "Alice");
        var rory = await CreateAsync(characters, 1002, "Rory");

        var changes = await RaceAsync(
            () => friends.RequestAsync(alice, "Rory", Cancel),
            () => friends.RequestAsync(rory, "Alice", Cancel));

        Assert.Single(changes, change => change.Outcome == FriendOutcome.Requested);
        Assert.Single(changes, change => change.Outcome == FriendOutcome.Confirmed);
        Assert.Equal(FriendRelationship.Confirmed, Assert.Single(await friends.ListAsync(alice, Cancel)).Relationship);
        Assert.Equal(FriendRelationship.Confirmed, Assert.Single(await friends.ListAsync(rory, Cancel)).Relationship);
    }

    [Fact]
    public async Task RejectionRemovesBothRowsAndANewRequestDoesNotReuseThem()
    {
        var (characters, friends) = await NewStoresAsync();
        await GivenAccountsAsync(1001, 1002);
        var alice = await CreateAsync(characters, 1001, "Alice");
        var rory = await CreateAsync(characters, 1002, "Rory");
        var request = await friends.RequestAsync(alice, "Rory", Cancel);

        Assert.Equal(FriendOutcome.Invalid, (await friends.SetBlockedAsync(alice, rory, request.Owner!.RecordId, true, Cancel)).Outcome);
        var rejected = await friends.AdmitAsync(rory, alice, "Alice", false, Cancel);
        Assert.Equal(FriendOutcome.Rejected, rejected.Outcome);
        Assert.Equal(request.Owner, rejected.Other);
        Assert.Empty(await friends.ListAsync(alice, Cancel));
        Assert.Empty(await friends.ListAsync(rory, Cancel));
        var requestedAgain = await friends.RequestAsync(alice, "Rory", Cancel);
        Assert.Equal(FriendOutcome.Requested, requestedAgain.Outcome);
        Assert.NotEqual(request.Owner.RecordId, requestedAgain.Owner!.RecordId);
    }

    [Fact]
    public async Task BlockingIsLocalAndDeletionRequiresTheOwnersMatchingId()
    {
        var (characters, friends) = await NewStoresAsync();
        await GivenAccountsAsync(1001, 1002);
        var alice = await CreateAsync(characters, 1001, "Alice");
        var rory = await CreateAsync(characters, 1002, "Rory");
        await friends.RequestAsync(alice, "Rory", Cancel);
        var confirmed = await friends.AdmitAsync(rory, alice, "Alice", true, Cancel);
        var aliceRow = confirmed.Other!;
        var roryRow = confirmed.Owner!;

        var block = await friends.SetBlockedAsync(alice, rory, aliceRow.RecordId, true, Cancel);
        Assert.Equal(FriendOutcome.BlockChanged, block.Outcome);
        Assert.Equal(aliceRow with { Relationship = FriendRelationship.Blocked }, Assert.Single(await friends.ListAsync(alice, Cancel)));
        Assert.Equal(roryRow, Assert.Single(await friends.ListAsync(rory, Cancel)));
        Assert.Equal(FriendOutcome.AlreadyFriends, (await friends.RequestAsync(rory, "Alice", Cancel)).Outcome);
        Assert.Equal(FriendOutcome.Invalid, (await friends.DeleteAsync(alice, rory, roryRow.RecordId, Cancel)).Outcome);
        Assert.Equal(aliceRow, (await friends.SetBlockedAsync(alice, rory, aliceRow.RecordId, false, Cancel)).Owner);

        var deleted = await friends.DeleteAsync(alice, rory, aliceRow.RecordId, Cancel);
        Assert.Equal(FriendOutcome.Deleted, deleted.Outcome);
        Assert.Equal(roryRow, deleted.Other);
        Assert.Empty(await friends.ListAsync(alice, Cancel));
        Assert.Empty(await friends.ListAsync(rory, Cancel));
    }

    [Fact]
    public async Task TheFinalSpotGoesToOnlyOneRequestAndCharacterDeletionFreesIt()
    {
        var (characters, friends) = await NewStoresAsync();
        const uint ownerAccount = 1001;
        var guestAccounts = Enumerable.Range(2000, IFriendStore.RecordLimit + 1).Select(id => (uint)id).ToArray();
        await GivenAccountsAsync([ownerAccount, .. guestAccounts]);
        var owner = await CreateAsync(characters, ownerAccount, "Alice");
        var guests = new List<uint>();
        foreach (var accountId in guestAccounts)
        {
            guests.Add(await CreateAsync(characters, accountId, $"Guest{accountId}"));
        }

        Assert.Equal(FriendOutcome.Self, (await friends.RequestAsync(owner, "ALICE", Cancel)).Outcome);
        Assert.Equal(FriendOutcome.NotFound, (await friends.RequestAsync(owner, "Unknown", Cancel)).Outcome);
        foreach (var accountId in guestAccounts[..^2])
        {
            Assert.Equal(FriendOutcome.Requested, (await friends.RequestAsync(owner, $"Guest{accountId}", Cancel)).Outcome);
        }

        var last = await RaceAsync(
            () => friends.RequestAsync(owner, $"Guest{guestAccounts[^2]}", Cancel),
            () => friends.RequestAsync(owner, $"Guest{guestAccounts[^1]}", Cancel));
        Assert.Single(last, change => change.Outcome == FriendOutcome.Requested);
        Assert.Single(last, change => change.Outcome == FriendOutcome.Full);
        Assert.Equal(IFriendStore.RecordLimit, (await friends.ListAsync(owner, Cancel)).Count);
        Assert.Equal(FriendOutcome.Confirmed, (await friends.AdmitAsync(guests[0], owner, "Alice", true, Cancel)).Outcome);

        Assert.True(await characters.DeleteAsync(guestAccounts[0], guests[0], Cancel));
        Assert.Empty(await friends.ListAsync(guests[0], Cancel));
        Assert.Equal(IFriendStore.RecordLimit - 1, (await friends.ListAsync(owner, Cancel)).Count);
        var missed = last[0].Outcome == FriendOutcome.Full ? guestAccounts[^2] : guestAccounts[^1];
        Assert.Equal(FriendOutcome.Requested, (await friends.RequestAsync(owner, $"Guest{missed}", Cancel)).Outcome);
    }

    private static async Task<uint> CreateAsync(ICharacterStore characters, uint accountId, string name)
    {
        var creation = await characters.CreateAsync(accountId, name, id => new Character(
            accountId, new CharacterInfo(id, name, 1, 0, 0, 300, 0, Gender.Male, 0, 0, 0, 0, 0, 0, 0, 0, 0, string.Empty),
            Character.AppearanceOf(Gender.Male, id, 1, new AppearanceSlot[AppearanceSlot.Count])), Cancel);
        Assert.Equal(CharacterCreationOutcome.Created, creation.Outcome);
        return creation.Character!.CharacterId;
    }

    private static async Task<FriendChange[]> RaceAsync(params Func<ValueTask<FriendChange>>[] operations)
    {
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = operations.Select(async operation =>
        {
            await start.Task;
            return await operation();
        }).ToArray();
        start.SetResult();
        return await Task.WhenAll(pending);
    }
}

public sealed class InMemoryFriendStoreTests : FriendStoreTests
{
    protected override Task<(ICharacterStore Characters, IFriendStore Friends)> NewStoresAsync()
    {
        var characters = new InMemoryCharacterStore();
        return Task.FromResult<(ICharacterStore, IFriendStore)>((characters, new InMemoryFriendStore(characters)));
    }

    protected override Task GivenAccountsAsync(params uint[] accountIds) => Task.CompletedTask;

    protected override IFriendStore Reopen(IFriendStore friends) => friends;
}

[Collection(nameof(PostgresServer))]
public sealed class PostgresFriendStoreTests(PostgresServer server) : FriendStoreTests, IAsyncDisposable
{
    private TestDatabase? _database;

    protected override async Task<(ICharacterStore Characters, IFriendStore Friends)> NewStoresAsync()
    {
        _database = await server.NewDatabaseAsync(TestContext.Current.CancellationToken);
        var source = _database.Open();
        return (new PostgresCharacterStore(source, ItemTable.None), new PostgresFriendStore(source));
    }

    protected override async Task GivenAccountsAsync(params uint[] accountIds)
    {
        foreach (var accountId in accountIds)
        {
            await _database!.ExecuteAsync(
                "INSERT INTO accounts (account_id, player_id, email, hashed_password, gender) " +
                $"VALUES ({accountId}, {accountId}, 'friend{accountId}@example.test', 'x', 1)", TestContext.Current.CancellationToken);
        }
    }

    protected override IFriendStore Reopen(IFriendStore friends) => new PostgresFriendStore(_database!.Open());

    public async ValueTask DisposeAsync()
    {
        if (_database is not null)
        {
            await _database.DisposeAsync();
        }
    }
}
