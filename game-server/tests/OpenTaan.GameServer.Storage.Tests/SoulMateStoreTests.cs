using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.SoulMates;
using OpenTaan.GameServer.Storage;
using OpenTaan.Protocol.Accounts;
using OpenTaan.Protocol.Characters;

namespace OpenTaan.Tests.Storage;

/// <summary>Soul mate state and concurrency as exercised against both storage implementations.</summary>
public abstract class SoulMateStoreTests
{
    protected TestClock Clock { get; } = new();

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    protected abstract Task<(ICharacterStore Characters, ISoulMateStore SoulMates)> NewStoresAsync();

    protected abstract Task GivenAccountsAsync(params uint[] accountIds);

    protected abstract ISoulMateStore Reopen(ISoulMateStore soulMates);

    [Fact]
    public async Task ACanonicalInvitationSurvivesReopeningAndBecomesOneRelationshipWithTwoViews()
    {
        var (characters, mates) = await NewStoresAsync();
        await GivenAccountsAsync(1001, 1002);
        var alice = await CreateAsync(characters, 1001, "Alice");
        var rong = await CreateAsync(characters, 1002, "Rồng");

        Assert.Equal(SoulMateOutcome.Invalid, await InviteAsync(mates, alice, "Alice"));
        Assert.Equal(SoulMateOutcome.Missing, await InviteAsync(mates, alice, "Unknown"));
        Assert.Equal(SoulMateOutcome.Offline, (await mates.InviteAsync(alice.CharacterId, "Rồng", _ => false, Cancel)).Outcome);
        var invited = await mates.InviteAsync(alice.CharacterId, " rỒNG ", Online, Cancel);
        Assert.Equal(SoulMateOutcome.Invited, invited.Outcome);
        Assert.Equal(new SoulMatePeer(rong.CharacterId, "Rồng"), invited.Target);
        Assert.Equal(SoulMateOutcome.AlreadyInvited, await InviteAsync(mates, alice, "Rồng"));
        Assert.Empty(await mates.ListAsync(alice.CharacterId, Cancel));

        mates = Reopen(mates);
        Clock.Advance(TimeSpan.FromSeconds(3));
        Assert.Equal(SoulMateOutcome.Accepted, await AnswerAsync(mates, rong, alice));
        mates = Reopen(mates);
        Assert.Equal(new SoulMateRecord(rong.CharacterId, "Rồng", 1, rong.Appearance, Clock.GetUtcNow(), 0, 0, string.Empty),
            Assert.Single(await mates.ListAsync(alice.CharacterId, Cancel)));
        Assert.Equal(new SoulMateRecord(alice.CharacterId, "Alice", 1, alice.Appearance, Clock.GetUtcNow(), 0, 0, string.Empty),
            Assert.Single(await mates.ListAsync(rong.CharacterId, Cancel)));
        Assert.Equal(SoulMateOutcome.Missing, await AnswerAsync(mates, rong, alice));
        Assert.Equal(SoulMateOutcome.AlreadyMates, await InviteAsync(mates, rong, "Alice"));
    }

    [Fact]
    public async Task InvalidExpiredDeniedAndOfflineAnswersCannotCreateARelationship()
    {
        var (characters, mates) = await NewStoresAsync();
        await GivenAccountsAsync(1001, 1002, 1003);
        var alice = await CreateAsync(characters, 1001, "Alice");
        var rory = await CreateAsync(characters, 1002, "Rory");
        var jane = await CreateAsync(characters, 1003, "Jane");
        Assert.Equal(SoulMateOutcome.Invited, await InviteAsync(mates, alice, "Rory"));
        Assert.Equal(SoulMateOutcome.Missing, await AnswerAsync(mates, jane, alice));

        Clock.Advance(TimeSpan.FromSeconds(90));
        Assert.Equal(SoulMateOutcome.AlreadyInvited, await InviteAsync(mates, alice, "Rory"));
        Clock.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(SoulMateOutcome.Missing, await AnswerAsync(mates, rory, alice));
        Assert.Equal(SoulMateOutcome.Invited, await InviteAsync(mates, alice, "Rory"));
        Assert.Equal(SoulMateOutcome.Denied, (await mates.AnswerAsync(rory.CharacterId, alice.CharacterId, false, Online, Cancel)).Outcome);
        Assert.Equal(SoulMateOutcome.Missing, await AnswerAsync(mates, rory, alice));

        Assert.Equal(SoulMateOutcome.Invited, await InviteAsync(mates, alice, "Rory"));
        Assert.Equal(SoulMateOutcome.Offline, (await mates.AnswerAsync(rory.CharacterId, alice.CharacterId, true, _ => false, Cancel)).Outcome);
        Assert.Equal(SoulMateOutcome.Missing, await AnswerAsync(mates, rory, alice));
        Assert.Empty(await mates.ListAsync(alice.CharacterId, Cancel));
        Assert.Empty(await mates.ListAsync(rory.CharacterId, Cancel));
    }

    [Fact]
    public async Task RacingAnswersCanOnlyClaimOneRemainingSpot()
    {
        var (characters, mates) = await NewStoresAsync();
        await GivenAccountsAsync(1001, 1002, 1003, 1004);
        var alice = await CreateAsync(characters, 1001, "Alice");
        var rory = await CreateAsync(characters, 1002, "Rory");
        var jane = await CreateAsync(characters, 1003, "Jane");
        var bill = await CreateAsync(characters, 1004, "Bill");
        Assert.Equal(SoulMateOutcome.Invited, await InviteAsync(mates, rory, "Alice"));
        Assert.Equal(SoulMateOutcome.Accepted, await AnswerAsync(mates, alice, rory));
        Assert.Equal(SoulMateOutcome.Invited, await InviteAsync(mates, jane, "Alice"));
        Assert.Equal(SoulMateOutcome.Invited, await InviteAsync(mates, bill, "Alice"));

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var replies = new[] { jane, bill }.Select(async requester =>
        {
            await start.Task;
            return await AnswerAsync(mates, alice, requester);
        }).ToArray();
        start.SetResult();
        var outcomes = await Task.WhenAll(replies);

        Assert.Single(outcomes, outcome => outcome == SoulMateOutcome.Accepted);
        Assert.Single(outcomes, outcome => outcome == SoulMateOutcome.TargetFull);
        Assert.Equal(2, (await mates.ListAsync(alice.CharacterId, Cancel)).Count);
        var missed = outcomes[0] == SoulMateOutcome.TargetFull ? jane : bill;
        Assert.Empty(await mates.ListAsync(missed.CharacterId, Cancel));
        Assert.Equal(SoulMateOutcome.RequesterFull, await InviteAsync(mates, alice, missed.Name));
        Assert.Equal(SoulMateOutcome.TargetFull, await InviteAsync(mates, missed, alice.Name));
    }

    [Fact]
    public async Task DissolvingClearsBothSidesAndPreventsStaleCrossedAnswersFromRestoringThem()
    {
        var (characters, mates) = await NewStoresAsync();
        await GivenAccountsAsync(1001, 1002, 1003);
        var alice = await CreateAsync(characters, 1001, "Alice");
        var rory = await CreateAsync(characters, 1002, "Rory");
        var jane = await CreateAsync(characters, 1003, "Jane");
        Assert.Equal(SoulMateOutcome.Invited, await InviteAsync(mates, alice, "Rory"));
        Assert.Equal(SoulMateOutcome.Invited, await InviteAsync(mates, rory, "Alice"));
        Assert.Equal(SoulMateOutcome.Accepted, await AnswerAsync(mates, rory, alice));

        Assert.Equal(CharacterDeletion.NotOwned, await characters.DeleteWithStatusAsync(jane.AccountId, rory.CharacterId, Cancel));
        Assert.Equal(CharacterDeletion.HasSoulMate, await characters.DeleteWithStatusAsync(alice.AccountId, alice.CharacterId, Cancel));
        Assert.Equal(CharacterDeletion.HasSoulMate, await characters.DeleteWithStatusAsync(rory.AccountId, rory.CharacterId, Cancel));
        Assert.Equal(SoulMateOutcome.Missing, (await mates.DeleteAsync(jane.CharacterId, rory.CharacterId, Cancel)).Outcome);
        Assert.Equal(SoulMateOutcome.Deleted, (await mates.DeleteAsync(alice.CharacterId, rory.CharacterId, Cancel)).Outcome);
        Assert.Equal(SoulMateOutcome.Missing, await AnswerAsync(mates, alice, rory));
        Assert.Empty(await mates.ListAsync(alice.CharacterId, Cancel));
        Assert.Empty(await mates.ListAsync(rory.CharacterId, Cancel));
        Assert.Equal(CharacterDeletion.Deleted, await characters.DeleteWithStatusAsync(rory.AccountId, rory.CharacterId, Cancel));
    }

    [Fact]
    public async Task BonusSettingsAreIndependentByCharacterAndSlotAndSurviveReopening()
    {
        var (characters, mates) = await NewStoresAsync();
        await GivenAccountsAsync(1001, 1002);
        var alice = await CreateAsync(characters, 1001, "Alice");
        var rory = await CreateAsync(characters, 1002, "Rory");

        Assert.Equal(default, await mates.BonusAsync(alice.CharacterId, 0, Cancel));
        Assert.False(await mates.SetBonusAsync(alice.CharacterId, 2, new SoulMateBonus(true, true), Cancel));
        Assert.False(await mates.SetBonusAsync(0, 0, new SoulMateBonus(true, true), Cancel));
        Assert.True(await mates.SetBonusAsync(alice.CharacterId, 0, new SoulMateBonus(true, false), Cancel));
        Assert.True(await mates.SetBonusAsync(alice.CharacterId, 1, new SoulMateBonus(false, true), Cancel));

        mates = Reopen(mates);
        Assert.Equal(new SoulMateBonus(true, false), await mates.BonusAsync(alice.CharacterId, 0, Cancel));
        Assert.Equal(new SoulMateBonus(false, true), await mates.BonusAsync(alice.CharacterId, 1, Cancel));
        Assert.Equal(default, await mates.BonusAsync(rory.CharacterId, 0, Cancel));
        Assert.True(await mates.SetBonusAsync(alice.CharacterId, 0, default, Cancel));
        Assert.Equal(default, await mates.BonusAsync(alice.CharacterId, 0, Cancel));
    }

    private static async Task<Character> CreateAsync(ICharacterStore characters, uint accountId, string name)
    {
        var created = await characters.CreateAsync(accountId, name, id => new Character(
            accountId, new CharacterInfo(id, name, 1, 0, 0, 300, 0, Gender.Male, 0, 0, 0, 0, 0, 0, 0, 0, 0, string.Empty),
            Character.AppearanceOf(Gender.Male, id, 1, new AppearanceSlot[AppearanceSlot.Count])), Cancel);
        Assert.Equal(CharacterCreationOutcome.Created, created.Outcome);
        return created.Character!;
    }

    private static async Task<SoulMateOutcome> InviteAsync(ISoulMateStore store, Character requester, string name) =>
        (await store.InviteAsync(requester.CharacterId, name, Online, Cancel)).Outcome;

    private static async Task<SoulMateOutcome> AnswerAsync(ISoulMateStore store, Character answerer, Character requester) =>
        (await store.AnswerAsync(answerer.CharacterId, requester.CharacterId, true, Online, Cancel)).Outcome;

    private static bool Online(uint _) => true;

    protected sealed class TestClock : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.UnixEpoch;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan elapsed) => _now += elapsed;
    }
}

public sealed class InMemorySoulMateStoreTests : SoulMateStoreTests
{
    protected override Task<(ICharacterStore Characters, ISoulMateStore SoulMates)> NewStoresAsync()
    {
        var characters = new InMemoryCharacterStore();
        return Task.FromResult<(ICharacterStore, ISoulMateStore)>((characters, new InMemorySoulMateStore(characters, Clock)));
    }

    protected override Task GivenAccountsAsync(params uint[] accountIds) => Task.CompletedTask;

    protected override ISoulMateStore Reopen(ISoulMateStore soulMates) => soulMates;
}

[Collection(nameof(PostgresServer))]
public sealed class PostgresSoulMateStoreTests(PostgresServer server) : SoulMateStoreTests, IAsyncDisposable
{
    private TestDatabase? _database;

    protected override async Task<(ICharacterStore Characters, ISoulMateStore SoulMates)> NewStoresAsync()
    {
        _database = await server.NewDatabaseAsync(TestContext.Current.CancellationToken);
        var source = _database.Open();
        var characters = new PostgresCharacterStore(source);
        return (characters, new PostgresSoulMateStore(source, characters, Clock));
    }

    protected override async Task GivenAccountsAsync(params uint[] accountIds)
    {
        foreach (var accountId in accountIds)
        {
            await _database!.ExecuteAsync(
                "INSERT INTO accounts (account_id, player_id, email, hashed_password, gender) " +
                $"VALUES ({accountId}, {accountId}, 'mate{accountId}@example.test', 'x', 1)", TestContext.Current.CancellationToken);
        }
    }

    protected override ISoulMateStore Reopen(ISoulMateStore soulMates)
    {
        var source = _database!.Open();
        return new PostgresSoulMateStore(source, new PostgresCharacterStore(source), Clock);
    }

    public async ValueTask DisposeAsync()
    {
        if (_database is not null)
        {
            await _database.DisposeAsync();
        }
    }
}
