using Npgsql;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Mail;
using OpenTaan.Protocol.Mail;

namespace OpenTaan.GameServer.Storage;

public sealed partial class PostgresCharacterStore : IMailStore
{
    private const string MailColumns = "mail_id, sent_at, sender_name, kind, title, body, state, gold, expires_at";
    private const string MailboxSql = "SELECT " + MailColumns
        + " FROM character_mail WHERE owner_id = $1 ORDER BY sent_at DESC, mail_id DESC";
    private const string FindLetterSql = "SELECT " + MailColumns + " FROM character_mail WHERE owner_id = $1 AND mail_id = $2";
    private const string LockMailOwnerSql =
        "SELECT account_id, gold FROM characters WHERE character_id = $1 FOR UPDATE";
    private const string LockLetterParticipantsSql =
        """
        SELECT character_id, account_id, name, name_key, gold
        FROM characters
        WHERE character_id = $1 OR name_key = $2
        ORDER BY character_id FOR UPDATE
        """;
    private const string InsertLetterSql =
        """
        INSERT INTO character_mail (owner_id, sender_name, kind, title, body, sent_at, gold, expires_at)
        VALUES ($1, $2, $3, $4, $5, $6, NULLIF($7::bigint, 0), NULLIF($8::bigint, -1))
        """;
    private const string SetMailGoldSql = "UPDATE characters SET gold = $2 WHERE character_id = $1";
    private const string SetMailStateSql = "UPDATE character_mail SET state = $3 WHERE owner_id = $1 AND mail_id = $2";
    private const string DeleteLetterSql = "DELETE FROM character_mail WHERE owner_id = $1 AND mail_id = $2";

    public async ValueTask<IReadOnlyList<MailInfo>> ReadMailboxAsync(uint ownerId, CancellationToken cancellationToken)
    {
        await using var command = database.CreateCommand(MailboxSql).With((long)ownerId);
        return await ReadMailboxAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask<MailSend> SendLetterAsync(uint senderId, string recipient, MailKind kind, string title, string body,
        uint sentAt, CancellationToken cancellationToken)
    {
        if (MailRules.Postage(kind) is not { } postage || !MailRules.ValidText(title, body))
        {
            return new(SendMailResult.Invalid);
        }

        if (!CharacterNames.IsValid(recipient))
        {
            return new(SendMailResult.RecipientNotFound);
        }

        await using var connection = await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var key = CharacterNames.KeyOf(recipient);
        var (sender, target) = await LetterParticipantsAsync(connection, transaction, senderId, key, cancellationToken)
            .ConfigureAwait(false);
        if (sender is null)
        {
            return new(SendMailResult.Invalid);
        }

        if (target is not { } owner)
        {
            return new(SendMailResult.RecipientNotFound);
        }

        if (sender.Gold < postage)
        {
            return new(SendMailResult.InsufficientGold);
        }

        var letter = MailRules.Letter(0, sentAt, sender.Name, kind, title, body);
        if (!await InsertLetterAsync(connection, transaction, owner.CharacterId, letter, null, cancellationToken).ConfigureAwait(false))
        {
            return new(SendMailResult.Failed);
        }

        var gold = sender.Gold - postage;
        await ExecuteAsync(connection, transaction, SetMailGoldSql, cancellationToken, (long)senderId, (long)gold).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new(SendMailResult.Sent, owner, gold);
    }

    public async ValueTask<MailRecipient?> DeliverGoldAsync(uint ownerId, string title, string body, uint amount,
        uint sentAt, uint? expiresAt, CancellationToken cancellationToken)
    {
        if (amount == 0 || !MailRules.ValidText(title, body))
        {
            return null;
        }

        await using var connection = await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var owner = await LockMailboxAsync(connection, transaction, ownerId, cancellationToken).ConfigureAwait(false);
        if (owner is null)
        {
            return null;
        }

        var letter = MailRules.Letter(0, sentAt, "System", MailKind.System, title, body, amount: amount);
        if (!await InsertLetterAsync(connection, transaction, ownerId, letter, expiresAt, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new(owner.Value.AccountId, ownerId);
    }

    public async ValueTask<MailChange> ChangeMailStateAsync(uint ownerId, uint mailId, MailState state,
        CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (await LockMailboxAsync(connection, transaction, ownerId, cancellationToken).ConfigureAwait(false) is null
            || await FindLetterAsync(connection, transaction, ownerId, mailId, cancellationToken).ConfigureAwait(false) is not { } row
            || !MailRules.CanChange(row.Letter.State, state))
        {
            return default;
        }

        if (state == MailState.Deleted)
        {
            await ExecuteAsync(connection, transaction, DeleteLetterSql, cancellationToken, (long)ownerId, (long)mailId)
                .ConfigureAwait(false);
        }
        else
        {
            await ExecuteAsync(connection, transaction, SetMailStateSql, cancellationToken, (long)ownerId, (long)mailId, (short)state)
                .ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new(true, state == MailState.Deleted && row.Letter.State == MailState.Unread);
    }

    public async ValueTask<MailClaim> ClaimGoldAsync(uint ownerId, uint mailId, IReadOnlyList<uint> attachmentIds, uint now,
        CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (await LockMailboxAsync(connection, transaction, ownerId, cancellationToken).ConfigureAwait(false) is not { } owner
            || await FindLetterAsync(connection, transaction, ownerId, mailId, cancellationToken).ConfigureAwait(false) is not { } row)
        {
            return new(AcceptMailResult.Failed);
        }

        var claim = MailRules.Claim(row.Letter, row.ExpiresAt, attachmentIds, now, owner.Gold);
        if (claim.Result != AcceptMailResult.Accepted)
        {
            return claim;
        }

        await ExecuteAsync(connection, transaction, SetMailGoldSql, cancellationToken, (long)ownerId, (long)claim.Gold)
            .ConfigureAwait(false);
        await ExecuteAsync(connection, transaction, SetMailStateSql, cancellationToken, (long)ownerId, (long)mailId,
            (short)MailState.Accepted).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return claim;
    }

    private static async Task<(MailSender? Sender, MailRecipient? Recipient)> LetterParticipantsAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, uint senderId, string nameKey,
        CancellationToken cancellationToken)
    {
        // Character rows are locked in the same order as match payouts. The recipient
        // lock serializes the snapshot size check with every other write to its mailbox.
        await using var command = Command(connection, transaction, LockLetterParticipantsSql, [(long)senderId, nameKey]);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        MailSender? sender = null;
        MailRecipient? recipient = null;
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var id = Unsigned(reader.GetInt64(0));
            if (id == senderId)
            {
                sender = new MailSender(reader.GetString(2), Unsigned(reader.GetInt64(4)));
            }

            if (reader.GetString(3) == nameKey)
            {
                recipient = new MailRecipient(Unsigned(reader.GetInt64(1)), id);
            }
        }

        return (sender, recipient);
    }

    private static async Task<(uint AccountId, uint Gold)?> LockMailboxAsync(NpgsqlConnection connection,
        NpgsqlTransaction transaction, uint ownerId, CancellationToken cancellationToken)
    {
        await using var command = Command(connection, transaction, LockMailOwnerSql, [(long)ownerId]);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? (Unsigned(reader.GetInt64(0)), Unsigned(reader.GetInt64(1)))
            : null;
    }

    private static async Task<bool> InsertLetterAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        uint ownerId, MailInfo letter, uint? expiresAt, CancellationToken cancellationToken)
    {
        await using var mailbox = Command(connection, transaction, MailboxSql, [(long)ownerId]);
        if (!MailRules.Fits(await ReadMailboxAsync(mailbox, cancellationToken).ConfigureAwait(false), letter))
        {
            return false;
        }

        await ExecuteAsync(connection, transaction, InsertLetterSql, cancellationToken,
            (long)ownerId, letter.Sender, (short)letter.Kind, letter.Title, letter.Body, (long)letter.SentAt,
            letter.Attachments.Count == 0 ? 0L : (long)letter.Attachments[0].Amount,
            expiresAt is { } expiry ? (long)expiry : -1L).ConfigureAwait(false);
        return true;
    }

    private static async Task<List<MailInfo>> ReadMailboxAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var letters = new List<MailInfo>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            letters.Add(ReadLetter(reader));
        }

        return letters;
    }

    private static async Task<(MailInfo Letter, uint? ExpiresAt)?> FindLetterAsync(NpgsqlConnection connection,
        NpgsqlTransaction transaction, uint ownerId, uint mailId, CancellationToken cancellationToken)
    {
        await using var command = Command(connection, transaction, FindLetterSql, [(long)ownerId, (long)mailId]);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? (ReadLetter(reader), reader.IsDBNull(8) ? null : Unsigned(reader.GetInt64(8)))
            : null;
    }

    private static MailInfo ReadLetter(NpgsqlDataReader reader) =>
        MailRules.Letter(Unsigned(reader.GetInt64(0)), Unsigned(reader.GetInt64(1)), reader.GetString(2),
            (MailKind)reader.GetInt16(3), reader.GetString(4), reader.GetString(5), (MailState)reader.GetInt16(6),
            reader.IsDBNull(7) ? 0 : Unsigned(reader.GetInt64(7)));

    private sealed record MailSender(string Name, uint Gold);
}
