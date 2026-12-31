using OpenTaan.GameServer.Accounts;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Guilds;
using OpenTaan.Protocol;
using OpenTaan.Protocol.Accounts;
using OpenTaan.Tests.GameServer;

namespace OpenTaan.Tests.Storage;

/// <summary>The character contract, against characters held in memory.</summary>
public sealed class InMemoryCharacterStoreTests : CharacterStoreContract
{
    // Where the characters' accounts keep their cash.
    private readonly InMemoryAccountStore _accounts = new(StartingCash);

    protected override Task<ICharacterStore> NewStoreAsync() => Task.FromResult<ICharacterStore>(new InMemoryCharacterStore(_accounts) { ItemTable = ItemTable });

    // Memory has no connections to open again: what it holds is what it reads.
    protected override Task<ICharacterStore> ReopenAsync(ICharacterStore store) => Task.FromResult(store);

    protected override IGuildStore GuildsOf(ICharacterStore store) => new InMemoryGuildStore((InMemoryCharacterStore)store, GuildSettings);

    // Memory numbers accounts as it makes them, from 1001, as the tests give them.
    protected override async Task GivenAccountsAsync(params uint[] accountIds)
    {
        foreach (var accountId in accountIds)
        {
            var password = await SessionHarness.FastPasswords.HashAsync(new Secret("digest"), Cancel);
            var account = await _accounts.FindOrCreateAsync(AddressOf(accountId), password, Gender.Male, Cancel);
            Assert.Equal(accountId, account.AccountId);
        }
    }

    protected override async Task<uint> CashOfAsync(uint accountId) => (await _accounts.FindAsync(AddressOf(accountId), Cancel))!.Cash;

    private static string AddressOf(uint accountId) => $"player{accountId}@example.test";
}
