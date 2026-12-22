using OpenTaan.Protocol.Accounts;

namespace OpenTaan.GameServer.Accounts;

/// <summary>Accounts held in memory, gone when the process stops. The store until the database stage.</summary>
/// <remarks>
/// Addresses are compared exactly. Folding case would merge two accounts the client
/// treats as different, and let a guess against one count against the other.
/// </remarks>
/// <param name="startingCash">The cash a new account starts with.</param>
public sealed class InMemoryAccountStore(uint startingCash = 0) : IAccountStore
{
    // The first ids the reference sessions record: account 1001 is player 1.
    private const uint FirstAccountId = 1001;
    private const uint FirstLocalPlayerId = 1;

    private readonly Dictionary<string, Account> _accounts = new(StringComparer.Ordinal);
    private readonly Lock _lock = new();

    /// <inheritdoc/>
    public ValueTask<Account?> FindAsync(string emailAddress, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            return ValueTask.FromResult(_accounts.GetValueOrDefault(emailAddress));
        }
    }

    /// <inheritdoc/>
    public ValueTask<Account?> CreateAsync(string emailAddress, StoredPassword password, Gender gender, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            return ValueTask.FromResult(_accounts.ContainsKey(emailAddress) ? null : Add(emailAddress, password, gender));
        }
    }

    /// <inheritdoc/>
    public ValueTask<Account> FindOrCreateAsync(string emailAddress, StoredPassword password, Gender gender, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            return ValueTask.FromResult(_accounts.GetValueOrDefault(emailAddress) ?? Add(emailAddress, password, gender));
        }
    }

    /// <inheritdoc/>
    public ValueTask<Account?> ReplacePasswordAsync(uint accountId, StoredPassword password, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(password);

        lock (_lock)
        {
            if (Find(accountId) is not { } account)
            {
                return ValueTask.FromResult<Account?>(null);
            }

            var replaced = account with { Password = password };
            _accounts[account.EmailAddress] = replaced;
            return ValueTask.FromResult<Account?>(replaced);
        }
    }

    // The cash of an account, or null when there is no such account.
    internal uint? CashOf(uint accountId)
    {
        lock (_lock)
        {
            return Find(accountId)?.Cash;
        }
    }

    // Takes amount from an account's cash, which must hold it, and returns what is left.
    internal uint SpendCash(uint accountId, uint amount)
    {
        lock (_lock)
        {
            var account = Find(accountId) is { } found && found.Cash >= amount
                ? found
                : throw new InvalidOperationException($"Account {accountId} has less cash than {amount}.");
            _accounts[account.EmailAddress] = account with { Cash = account.Cash - amount };
            return account.Cash - amount;
        }
    }

    private Account? Find(uint accountId) => _accounts.Values.FirstOrDefault(account => account.AccountId == accountId);

    private Account Add(string emailAddress, StoredPassword password, Gender gender)
    {
        var count = (uint)_accounts.Count;
        var account = new Account(FirstAccountId + count, FirstLocalPlayerId + count, emailAddress, password, gender, startingCash);
        _accounts.Add(emailAddress, account);
        return account;
    }
}
