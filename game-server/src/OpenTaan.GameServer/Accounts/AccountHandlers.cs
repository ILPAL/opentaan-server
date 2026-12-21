using Microsoft.Extensions.Options;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol;
using OpenTaan.Protocol.Accounts;
using OpenTaan.Protocol.Characters;
using OpenTaan.Protocol.Connection;

namespace OpenTaan.GameServer.Accounts;

/// <summary>Checking, creating and logging in to accounts, and opening the connection a login arrives on.</summary>
/// <remarks>
/// The client plays up to two accounts at once, one per slot, and names the slot in
/// each request. A slot outside the two can only come from a modified client. It is
/// never echoed, because the client picks the step of its login flow to complete from
/// the slot it gets back, and it is never left unanswered, because that step would
/// then wait for good. The reply goes to slot 0 instead.
///
/// Email addresses are never logged: they identify a person.
///
/// A password is kept only as a hash of what the client sent (see <see cref="StoredPassword"/>).
/// Hashing is slow by design, so it is done only when its result is needed: to create an
/// account, and to check a login that needs its password checked.
/// </remarks>
public sealed partial class AccountHandlers(
    IAccountStore store,
    ICharacterStore characters,
    IOptions<AccountOptions> options,
    PasswordHasher passwords,
    ILogger<AccountHandlers> logger)
{
    private const int SlotCount = 2;
    private const byte SafeSlot = 0;

    /// <summary>
    /// Answers the request the client opens its login connection with, letting it go on
    /// to log in. The request describes the client and is not decoded; see
    /// <see cref="PqFirstPacket"/>.
    /// </summary>
    public ValueTask FirstPacketAsync(ClientSession session, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);

        // The time servers have always sent: the second day of the client's calendar, by
        // which nothing has expired yet.
        session.Send(new PrFirstPacket(Status: 0, ServerTime: new GameDateTime(1)));
        return ValueTask.CompletedTask;
    }

    /// <summary>Answers whether an account exists.</summary>
    public async ValueTask CheckAccountAsync(ClientSession session, PqCheckAccount request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);

        if (!IsSlot(request.AccountSlot))
        {
            LogInvalidSlot(logger, session.Id, nameof(PqCheckAccount), request.AccountSlot);
            session.Send(new PrCheckAccount(CheckAccountStatus.NotFound, SafeSlot));
            return;
        }

        var account = await store.FindAsync(request.EmailAddress, cancellationToken).ConfigureAwait(false);
        var status = account is null ? CheckAccountStatus.NotFound : CheckAccountStatus.Exists;
        session.Send(new PrCheckAccount(status, request.AccountSlot));
    }

    /// <summary>Creates an account, unless its address is taken.</summary>
    public async ValueTask CreateAccountAsync(ClientSession session, PqCreateAccount request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);

        if (!IsSlot(request.AccountSlot))
        {
            LogInvalidSlot(logger, session.Id, nameof(PqCreateAccount), request.AccountSlot);
            session.Send(new PrCreateAccount(CreateAccountStatus.Failed, SafeSlot));
            return;
        }

        // A taken address is answered before any hashing. The store still refuses one, for
        // two creations of one address at once.
        var created = await store.FindAsync(request.EmailAddress, cancellationToken).ConfigureAwait(false) is null
            ? await store.CreateAsync(
                request.EmailAddress,
                await passwords.HashAsync(request.PasswordHash, cancellationToken).ConfigureAwait(false),
                Chosen(request.Gender),
                cancellationToken).ConfigureAwait(false)
            : null;

        var status = created is null ? CreateAccountStatus.AlreadyExists : CreateAccountStatus.Created;
        session.Send(new PrCreateAccount(status, request.AccountSlot));
    }

    /// <summary>
    /// Logs in every account the request names, or none of them: the answer has one
    /// success flag for all of them.
    /// </summary>
    /// <remarks>
    /// An account is live on one connection at a time. A login naming one account in
    /// both slots, or an account another connection holds, is refused as already in the
    /// game, which returns the client to its login form. The newcomer is refused; the
    /// connection already playing is never closed for it, so knowing a password is not
    /// enough to throw a player out. Both checks come after the passwords, so a login
    /// attempt cannot tell anyone whether an account is online.
    /// </remarks>
    public async ValueTask UserLoginAsync(ClientSession session, PqUserLogin request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);

        if (session.IsLoggedIn)
        {
            LogSecondLogin(logger, session.Id);
            session.Close(CloseReason.SecondLogin);
            return;
        }

        if (request.Accounts.Count is 0 or > SlotCount)
        {
            LogInvalidAccountCount(logger, session.Id, request.Accounts.Count);
            session.Send(new PrUserLoginFailed(LoginRefusalReason.UnknownAccount));
            return;
        }

        var accounts = new List<Account>(request.Accounts.Count);
        foreach (var credential in request.Accounts)
        {
            var (account, refusal) = await AuthenticateAsync(session.Id, credential, cancellationToken).ConfigureAwait(false);
            if (account is null)
            {
                LogRefused(logger, session.Id, refusal, accounts.Count);
                session.Send(new PrUserLoginFailed(refusal));
                return;
            }

            accounts.Add(account);
        }

        // By account, not by address, so this holds however the store compares addresses.
        if (accounts.DistinctBy(account => account.AccountId).Count() != accounts.Count)
        {
            LogSameAccountTwice(logger, session.Id);
            session.Send(new PrUserLoginFailed(LoginRefusalReason.AlreadyInGame));
            return;
        }

        var holder = session.TryLogIn(accounts);
        if (holder is not null)
        {
            LogAlreadyInGame(logger, session.Id, holder.Id);
            session.Send(new PrUserLoginFailed(LoginRefusalReason.AlreadyInGame));
            return;
        }

        // Each account's characters, which the client's character screen lists.
        var catalogs = new List<CharacterCatalog>(accounts.Count);
        foreach (var account in accounts)
        {
            catalogs.Add(Character.CatalogOf(
                await characters.FindByAccountAsync(account.AccountId, cancellationToken).ConfigureAwait(false)));
        }

        LogLoggedIn(logger, session.Id, accounts.Count);

        session.Send(new PrUserLoginSucceeded(
            LocalPlayerId: session.PlayerId,
            Field24: 0,
            Accounts: [.. accounts.Select(account =>
                new AccountInfo(account.AccountId, TypeOf(account), 0, 0, account.Gender))],
            Catalogs: catalogs,
            Field28: 0,
            Field2C: string.Empty,
            Field30: 0));
    }

    /// <summary>Answers how much cash one of the connection's accounts has.</summary>
    /// <remarks>
    /// The client asks once per account slot as its channel screen opens, and again from
    /// its shop. A slot the connection does not hold is answered with slot 0's cash, and a
    /// connection that has not logged in is answered with none, so every request is
    /// answered and none echoes the slot it named.
    /// </remarks>
    public ValueTask UpdateCashAsync(ClientSession session, PcUpdateCash request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);

        if (!session.IsLoggedIn)
        {
            LogCashBeforeLogin(logger, session.Id);
            session.Send(new PcUpdateCash(Cash: 0, AccountSlot: SafeSlot));
            return ValueTask.CompletedTask;
        }

        var slot = request.AccountSlot;
        if (slot >= session.Accounts.Count)
        {
            LogCashSlotNotHeld(logger, session.Id, slot);
            slot = SafeSlot;
        }

        session.Send(new PcUpdateCash(session.Accounts[(int)slot].Cash, slot));
        return ValueTask.CompletedTask;
    }

    private async ValueTask<(Account? Account, LoginRefusalReason Refusal)> AuthenticateAsync(
        long connectionId,
        LoginAccountInfo credential,
        CancellationToken cancellationToken)
    {
        var account = await store.FindAsync(credential.EmailAddress, cancellationToken).ConfigureAwait(false);

        if (!options.Value.RequireRegistration)
        {
            // Any password logs in, so one is hashed only for an account that is new.
            return (account ?? await store.FindOrCreateAsync(
                credential.EmailAddress,
                await passwords.HashAsync(credential.PasswordHash, cancellationToken).ConfigureAwait(false),
                Gender.Male,
                cancellationToken).ConfigureAwait(false), default);
        }

        if (account is null)
        {
            return (null, LoginRefusalReason.UnknownAccount);
        }

        if (!await passwords.VerifyAsync(account.Password, credential.PasswordHash, cancellationToken).ConfigureAwait(false))
        {
            return (null, LoginRefusalReason.WrongPassword);
        }

        // Hashed with fewer rounds than new hashes take: the password has just been proved,
        // so this is the one moment it can be hashed again.
        if (passwords.NeedsRehash(account.Password))
        {
            var rehashed = await passwords.HashAsync(credential.PasswordHash, cancellationToken).ConfigureAwait(false);
            account = await store.ReplacePasswordAsync(account.AccountId, rehashed, cancellationToken).ConfigureAwait(false) ?? account;
            LogRehashed(logger, connectionId, account.AccountId, rehashed.Iterations);
        }

        return (account, default);
    }

    private AccountType TypeOf(Account account) =>
        options.Value.GameMasters.Contains(account.EmailAddress, StringComparer.Ordinal)
            ? AccountType.GameMaster
            : AccountType.Normal;

    private static bool IsSlot(byte slot) => slot < SlotCount;

    // An account sent to the client without a gender gets a character creator with no
    // appearance options, so one a modified client leaves unset becomes male.
    private static Gender Chosen(Gender gender) =>
        gender is Gender.Male or Gender.Female ? gender : Gender.Male;

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Connection {ConnectionId} sent {Packet} for account slot {Slot}, which no real client has; answered for slot 0")]
    private static partial void LogInvalidSlot(ILogger logger, long connectionId, string packet, byte slot);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Connection {ConnectionId} sent a login for {Count} accounts; a real client sends one or two")]
    private static partial void LogInvalidAccountCount(ILogger logger, long connectionId, int count);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Connection {ConnectionId} sent a second login after logging in; closing it")]
    private static partial void LogSecondLogin(ILogger logger, long connectionId);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Connection {ConnectionId}: login refused ({Reason}) at account {Position}")]
    private static partial void LogRefused(ILogger logger, long connectionId, LoginRefusalReason reason, int position);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Connection {ConnectionId}: login refused, one account named in both slots")]
    private static partial void LogSameAccountTwice(ILogger logger, long connectionId);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Connection {ConnectionId}: login refused, an account is live on connection {HolderId}")]
    private static partial void LogAlreadyInGame(ILogger logger, long connectionId, long holderId);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Connection {ConnectionId} asked for cash before logging in; answered with none")]
    private static partial void LogCashBeforeLogin(ILogger logger, long connectionId);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Connection {ConnectionId} asked for the cash of account slot {Slot}, which it does not hold; answered for slot 0")]
    private static partial void LogCashSlotNotHeld(ILogger logger, long connectionId, uint slot);

    [LoggerMessage(Level = LogLevel.Information, Message = "Connection {ConnectionId} logged in with {Accounts} account(s)")]
    private static partial void LogLoggedIn(ILogger logger, long connectionId, int accounts);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Connection {ConnectionId}: account {AccountId}'s password was hashed again, with {Iterations} rounds")]
    private static partial void LogRehashed(ILogger logger, long connectionId, uint accountId, int iterations);
}
