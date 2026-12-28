using Microsoft.Extensions.Options;
using OpenTaan.GameServer.Accounts;
using OpenTaan.GameServer.Inventories;
using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol.Characters;
using OpenTaan.Protocol.Items;

namespace OpenTaan.GameServer.Characters;

/// <summary>Creating, naming, selecting and deleting characters.</summary>
/// <remarks>
/// <para>
/// The client waits for each answer here with no time limit, its character screen
/// locked, so every request is answered, a refused one included. The one exception is
/// a selection that cannot be honoured: its answer has no way to refuse, so the
/// connection is closed instead.
/// </para>
/// <para>
/// The client stores the characters in a creation or deletion answer at the account
/// slot the answer names, without checking the slot. A slot the connection does not
/// hold can only come from a modified client; it is never echoed, and the answer goes
/// to slot 0 instead.
/// </para>
/// </remarks>
public sealed partial class CharacterHandlers(
    ICharacterStore store,
    IInventoryStore inventories,
    ItemAbilities abilities,
    ClientClock clock,
    IOptions<CharacterOptions> options,
    ILogger<CharacterHandlers> logger)
{
    private const byte SafeSlot = 0;

    /// <summary>
    /// Answers whether a character with the name exists. A name no client could have
    /// created is answered no without being looked up.
    /// </summary>
    /// <remarks>
    /// Answered in any state and every time: the client disables its "check name"
    /// button until an answer arrives, for as long as the process runs.
    /// </remarks>
    public async ValueTask ExistCharacterAsync(ClientSession session, PqExistCharacter request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);

        var exists = CharacterNames.IsValid(request.CharacterName)
            && await store.IsNameTakenAsync(request.CharacterName, cancellationToken).ConfigureAwait(false);
        session.Send(new PrExistCharacter(exists));
    }

    /// <summary>Answers whether a name can be given to a new character.</summary>
    /// <remarks>
    /// Anything but a valid, free name, asked after login, is answered as taken: the
    /// client shows nothing for any other answer, and leaves an earlier "available"
    /// standing.
    /// </remarks>
    public async ValueTask ConfirmNameAsync(ClientSession session, PqConfirmName request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);

        var available = session.IsLoggedIn
            && CharacterNames.IsValid(request.Name)
            && !await store.IsNameTakenAsync(request.Name, cancellationToken).ConfigureAwait(false);
        session.Send(new PrConfirmName(available ? ConfirmNameStatus.Available : ConfirmNameStatus.Taken));
    }

    /// <summary>Creates a character for one of the connection's accounts.</summary>
    /// <remarks>
    /// The name is checked again here: a real client checks it first, but an answer to
    /// an earlier check can arrive after the name in its box has changed.
    /// </remarks>
    public async ValueTask NewCharacterAsync(ClientSession session, PqNewCharacter request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);

        if (!Holds(session, request.AccountSlot))
        {
            LogSlotNotHeld(logger, session.Id, nameof(PqNewCharacter), request.AccountSlot);
            session.Send(new PrNewCharacter(NewCharacterStatus.Failed, SafeSlot, Catalog: null));
            return;
        }

        if (!CharacterNames.IsValid(request.Name))
        {
            LogInvalidName(logger, session.Id);
            session.Send(new PrNewCharacter(NewCharacterStatus.Failed, request.AccountSlot, Catalog: null));
            return;
        }

        var account = session.Accounts[request.AccountSlot];
        var creation = await store.CreateAsync(
            account.AccountId,
            request.Name,
            characterId => NewCharacter(characterId, account, request),
            cancellationToken).ConfigureAwait(false);

        switch (creation.Outcome)
        {
            case CharacterCreationOutcome.Created:
                LogCreated(logger, session.Id, creation.Character!.CharacterId, account.AccountId);
                var characters = await store.FindByAccountAsync(account.AccountId, cancellationToken).ConfigureAwait(false);
                session.Send(new PrNewCharacter(NewCharacterStatus.Created, request.AccountSlot, Character.CatalogOf(characters)));
                break;

            case CharacterCreationOutcome.NameTaken:
                session.Send(new PrNewCharacter(NewCharacterStatus.NameTaken, request.AccountSlot, Catalog: null));
                break;

            default:
                LogAccountHasCharacter(logger, session.Id, account.AccountId);
                session.Send(new PrNewCharacter(NewCharacterStatus.Failed, request.AccountSlot, Catalog: null));
                break;
        }
    }

    /// <summary>
    /// Starts play with one character per logged-in account, each of which must belong
    /// to the account in that position, and sends each one's items.
    /// </summary>
    /// <remarks>
    /// Items that have expired are sent as they are. The client finds them, asks about
    /// them, and tells the player which went when they are taken away. An item that should
    /// have abilities of its own and has none, such as a ring, is given them here, once.
    /// </remarks>
    public async ValueTask SelectCharacterAsync(ClientSession session, PqSelectCharacter request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);

        if (!session.IsLoggedIn || request.CharacterIds.Count != session.Accounts.Count)
        {
            LogSelectionCount(logger, session.Id, request.CharacterIds.Count, session.Accounts.Count);
            session.Close(CloseReason.InvalidSelection);
            return;
        }

        var selected = new List<Character>(request.CharacterIds.Count);
        for (var slot = 0; slot < request.CharacterIds.Count; slot++)
        {
            var account = session.Accounts[slot];
            var characters = await store.FindByAccountAsync(account.AccountId, cancellationToken).ConfigureAwait(false);
            var character = characters.FirstOrDefault(candidate => candidate.CharacterId == request.CharacterIds[slot]);
            if (character is null)
            {
                LogNotOwned(logger, session.Id, nameof(PqSelectCharacter), request.CharacterIds[slot], account.AccountId);
                session.Close(CloseReason.InvalidSelection);
                return;
            }

            selected.Add(character);
        }

        var owned = new List<IReadOnlyList<StoredItem>>(selected.Count);
        foreach (var characterId in selected.Select(character => character.CharacterId))
        {
            var items = await inventories.ReadItemsAsync(characterId, cancellationToken).ConfigureAwait(false);
            if (abilities.RollMissing(items) is { Count: > 0 } missing)
            {
                items = await inventories.GiveOptionsAsync(characterId, missing, cancellationToken).ConfigureAwait(false);
                LogAbilitiesGiven(logger, session.Id, characterId, missing.Count);
            }

            owned.Add(items);
        }

        session.SelectCharacters(selected);
        session.Send(new PrSelectCharacter(
            Characters: [.. selected.Select(character => character.Info)],
            ItemInventories: Inventories(owned, InventoryKind.Items),
            EquipmentInventories: Inventories(owned, InventoryKind.Equipment),
            BingoInventories: Inventories(owned, InventoryKind.Bingo),
            TutorialFlags: [.. selected.Select(character => character.HasFinishedTutorial ? (byte)1 : (byte)0)],
            SlotUnlockFlags: [.. selected.Select(_ => (byte)1)]));
    }

    /// <summary>Deletes a character, if it belongs to the account in the slot the request names.</summary>
    /// <remarks>
    /// A deletion always carries the account's characters as they are afterwards: the
    /// client has no other way to learn what is left. A character in a guild or with a soul
    /// mate must leave them before it can be deleted.
    /// </remarks>
    public async ValueTask DelCharacterAsync(ClientSession session, PqDelCharacter request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);

        if (!Holds(session, request.AccountSlot))
        {
            LogSlotNotHeld(logger, session.Id, nameof(PqDelCharacter), request.AccountSlot);
            session.Send(new PrDelCharacter(DeleteCharacterStatus.Failed, SafeSlot, Catalog: null));
            return;
        }

        var account = session.Accounts[request.AccountSlot];
        var deletion = await store.DeleteWithStatusAsync(account.AccountId, request.CharacterId, cancellationToken).ConfigureAwait(false);
        DeleteCharacterStatus? kept = deletion switch
        {
            CharacterDeletion.InGuild => DeleteCharacterStatus.InGuild,
            CharacterDeletion.HasSoulMate => DeleteCharacterStatus.HasSoulMate,
            CharacterDeletion.InGuildAndHasSoulMate => DeleteCharacterStatus.InGuildAndHasSoulMate,
            _ => null,
        };
        if (kept is { } reason)
        {
            session.Send(new PrDelCharacter(reason, request.AccountSlot, Catalog: null));
            return;
        }

        if (deletion != CharacterDeletion.Deleted)
        {
            LogNotOwned(logger, session.Id, nameof(PqDelCharacter), request.CharacterId, account.AccountId);
            session.Send(new PrDelCharacter(DeleteCharacterStatus.Failed, request.AccountSlot, Catalog: null));
            return;
        }

        LogDeleted(logger, session.Id, request.CharacterId, account.AccountId);
        session.ForgetSelection(request.CharacterId);
        var characters = await store.FindByAccountAsync(account.AccountId, cancellationToken).ConfigureAwait(false);
        session.Send(new PrDelCharacter(DeleteCharacterStatus.Deleted, request.AccountSlot, Character.CatalogOf(characters)));
    }

    /// <summary>Records that the connection's character finished the tutorial. Nothing answers it.</summary>
    /// <remarks>
    /// <para>
    /// The character is the one selected in the first account slot, the only one whose
    /// tutorial flag the client reads. The id in the packet is ignored: the client can
    /// send one it selected earlier, on another connection.
    /// </para>
    /// <para>
    /// The client can send this more than once for one tutorial, so a repeat changes
    /// nothing. Its arrival is no proof that anything was played, so it must never earn
    /// a reward on its own.
    /// </para>
    /// </remarks>
    public async ValueTask TutorialFinishedAsync(ClientSession session, PcTutorialFinished report, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(report);

        if (session.SelectedCharacterIds.Count == 0)
        {
            LogTutorialWithoutSelection(logger, session.Id);
            return;
        }

        var characterId = session.SelectedCharacterIds[0];
        if (await store.FinishTutorialAsync(characterId, cancellationToken).ConfigureAwait(false))
        {
            LogTutorialFinished(logger, session.Id, characterId);
        }
    }

    private static bool Holds(ClientSession session, byte slot) => slot < session.Accounts.Count;

    private Character NewCharacter(uint characterId, Account account, PqNewCharacter request)
    {
        var start = options.Value.Start;
        var bar = LevelTable.BarAt(Character.StartingLevel)
            ?? throw new InvalidOperationException("The first level is in the table of levels");
        var info = new CharacterInfo(
            CharacterId: characterId,
            Name: request.Name,
            Level: Character.StartingLevel,
            CurrentExperience: 0,
            ExperienceFloor: bar.Floor,
            ExperienceCeiling: bar.Ceiling,
            Gold: start.Gold,
            Gender: account.Gender,
            RankPlacement: start.RankPlacement,
            RankScore: start.RankScore,
            LeagueMoney: start.LeagueMoney,
            SoulPoints: start.SoulPoints,
            Wins: start.Wins,
            Losses: start.Losses,
            ForceMedals: start.ForceMedals,
            KillMedals: start.KillMedals,
            SupportMedals: start.SupportMedals,
            GuildName: string.Empty);

        var appearance = Character.AppearanceOf(account.Gender, characterId, Character.StartingLevel, CreatorChoices(request.Appearance));
        return new Character(account.AccountId, info, appearance);
    }

    private AppearanceSlot[] CreatorChoices(IReadOnlyList<AppearanceSlot> requested)
    {
        var parts = options.Value.CreatorParts;
        return [.. requested.Select((slot, position) => parts.Contains(position) ? slot : default)];
    }

    private Inventory[] Inventories(List<IReadOnlyList<StoredItem>> owned, InventoryKind kind) =>
        [.. owned.Select((items, slot) => ClientInventory.Of(slot, kind, items, clock))];

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Connection {ConnectionId}: {Count} item(s) of character {CharacterId} had no abilities of their own and were given them")]
    private static partial void LogAbilitiesGiven(ILogger logger, long connectionId, uint characterId, int count);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Connection {ConnectionId} sent {Packet} for account slot {Slot}, which it does not hold; answered for slot 0")]
    private static partial void LogSlotNotHeld(ILogger logger, long connectionId, string packet, byte slot);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Connection {ConnectionId} asked to create a character with a name the client's rules refuse")]
    private static partial void LogInvalidName(ILogger logger, long connectionId);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Connection {ConnectionId} asked to create a second character for account {AccountId}")]
    private static partial void LogAccountHasCharacter(ILogger logger, long connectionId, uint accountId);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Connection {ConnectionId} created character {CharacterId} for account {AccountId}")]
    private static partial void LogCreated(ILogger logger, long connectionId, uint characterId, uint accountId);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Connection {ConnectionId} selected {Count} character(s) with {Accounts} account(s) logged in; closing it")]
    private static partial void LogSelectionCount(ILogger logger, long connectionId, int count, int accounts);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Connection {ConnectionId} sent {Packet} for character {CharacterId}, which account {AccountId} does not have")]
    private static partial void LogNotOwned(ILogger logger, long connectionId, string packet, uint characterId, uint accountId);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Connection {ConnectionId} deleted character {CharacterId} of account {AccountId}")]
    private static partial void LogDeleted(ILogger logger, long connectionId, uint characterId, uint accountId);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Connection {ConnectionId} finished the tutorial with character {CharacterId}")]
    private static partial void LogTutorialFinished(ILogger logger, long connectionId, uint characterId);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Connection {ConnectionId} reported a finished tutorial with no character selected; ignored")]
    private static partial void LogTutorialWithoutSelection(ILogger logger, long connectionId);
}
