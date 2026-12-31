using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Inventories;
using OpenTaan.GameServer.Matches;
using OpenTaan.GameServer.Rooms;
using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol.Characters;
using OpenTaan.Protocol.Items;
using OpenTaan.Protocol.Quests;

namespace OpenTaan.GameServer.Quests;

/// <summary>The quests of the characters a connection plays: giving them, sending them, giving their rewards and dropping them.</summary>
/// <remarks>
/// The client changes its list of quests only as it is told, so every request is answered,
/// and a refusal leaves the list as it was.
/// </remarks>
public sealed partial class QuestHandlers(
    QuestCatalog catalog,
    IQuestStore store,
    QuestNews news,
    ICharacterStore characters,
    ItemTable itemTable,
    ItemAbilities abilities,
    RoomDirectory rooms,
    MatchPayouts payouts,
    ClientClock clock,
    TimeProvider time,
    ILogger<QuestHandlers> logger)
{
    /// <summary>Gives each character of a connection entering a lobby the quests due to it, and sends it all it has.</summary>
    /// <remarks>
    /// <para>
    /// Every entry sends the whole list, in place of what the client held, so that a new day's
    /// quests, or those of a level just reached, are there without logging in again. A quest
    /// the host has taken out of the file since is kept and not sent.
    /// </para>
    /// <para>
    /// A quest that is done as it is given, as the day's check-in is, is told to be done too:
    /// the client then opens its window of quests on it. That happens on the entry that gives
    /// it and no other, so once a day.
    /// </para>
    /// </remarks>
    public async ValueTask EnteredLobbyAsync(ClientSession session, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);

        if (catalog.Count == 0)
        {
            return;
        }

        for (var slot = 0; slot < session.SelectedCharacterIds.Count; slot++)
        {
            var characterId = session.SelectedCharacterIds[slot];
            if (await store.GiveDueAsync(characterId, catalog, clock, time.GetUtcNow(), cancellationToken).ConfigureAwait(false) is not { } character)
            {
                continue;
            }

            foreach (var unknown in character.Quests.Where(quest => quest.State == QuestState.Active && catalog.Find(quest.QuestId) is null))
            {
                LogUnknownQuest(logger, session.Id, characterId, unknown.QuestId);
            }

            news.Send(session, (byte)slot, new QuestGains(character, character.Level, Changed: null));
        }
    }

    /// <summary>Drops a quest of a character the connection plays, as its client asks, and answers.</summary>
    public async ValueTask AbandonAsync(ClientSession session, QqAbandon request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);

        var slot = request.CharacterSlot;
        var dropped = slot < session.SelectedCharacterIds.Count
            && await store.DropAsync(session.SelectedCharacterIds[slot], request.QuestId, catalog, clock, time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        if (dropped)
        {
            LogDropped(logger, session.Id, session.SelectedCharacterIds[slot], request.QuestId);
        }
        else
        {
            LogDropRefused(logger, session.Id, request.QuestId, slot);
        }

        session.Send(new QrAbandon(slot, request.QuestId, dropped ? QuestAbandonStatus.Dropped : QuestAbandonStatus.Refused));
    }

    /// <summary>Counts an emotion the client says enough characters in its waiting room showed together, for the quest it names.</summary>
    /// <remarks>
    /// The client asks for no answer and tells its player nothing, so a report that cannot be
    /// true is only logged. It keeps three minutes between its reports itself.
    /// </remarks>
    public async ValueTask EmotionShownAsync(ClientSession session, PcQuestEmotion report, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(report);

        var slot = report.CharacterSlot;
        var goals = catalog.Find(report.QuestId)?.Goals ?? [];
        var asked = goals.OfType<ShowEmotionGoal>().FirstOrDefault(goal => goal.Emotion == report.EmotionId);
        if (slot >= session.SelectedCharacterIds.Count
            || asked is null
            || !rooms.CountEmotion(session, session.SelectedCharacterIds[slot], asked.Players)
            || await store.CountAsync(session.SelectedCharacterIds[slot], report.QuestId, (byte)goals.TakeWhile(goal => goal != asked).Count(),
                catalog, cancellationToken).ConfigureAwait(false) is not { } gains)
        {
            LogEmotionNotCounted(logger, session.Id, report.EmotionId, report.QuestId, slot);
            return;
        }

        news.Send(session, slot, gains);
    }

    /// <summary>Gives a character the connection plays the reward of a quest it has done, as its client asks, and answers.</summary>
    /// <remarks>
    /// The client prints a daily quest's rewards doubled for a character that wears a
    /// necklace, so they are given so, unless the necklace has expired. The quests the claim
    /// opens are given and sent with it.
    /// </remarks>
    public async ValueTask ClaimAsync(ClientSession session, QqReward request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);

        var slot = request.CharacterSlot;
        if (slot >= session.SelectedCharacterIds.Count
            || catalog.Find(request.QuestId) is not { } quest
            || (quest.Choices.Count > 0 && !(request.ChoiceIndex < quest.Choices.Count)))
        {
            Refuse(session, slot, request.QuestId, QuestClaimOutcome.NoSuchQuest);
            return;
        }

        // The client names no choice for a quest that offers none.
        var choice = quest.Choices.Count > 0 ? quest.Choices[(int)request.ChoiceIndex!.Value] : null;
        await payouts.InProgressOrderAsync(
            () => ClaimInTurnAsync(session, slot, quest, choice, cancellationToken), cancellationToken).ConfigureAwait(false);
    }

    // The character and the time are read once every payment before this one is made, so that
    // the necklace, the level and the day are those of one moment. Nothing is read after the
    // claim is kept: what it changed is told whole or, on a connection that closed, not at all.
    private async ValueTask<QuestClaimOutcome> ClaimInTurnAsync(
        ClientSession session, byte slot, QuestDefinition quest, QuestRewardDefinition? choice, CancellationToken cancellationToken)
    {
        if (await characters.FindByIdAsync(session.SelectedCharacterIds[slot], cancellationToken).ConfigureAwait(false) is not { } character)
        {
            return Refuse(session, slot, quest.Id, QuestClaimOutcome.NoSuchQuest);
        }

        var now = time.GetUtcNow();
        var doubled = quest.Daily && character.Worn.OptionsAt(now).Options.Any(option => option.Type == AbilityTypes.Necklace);
        IReadOnlyList<QuestRewardDefinition> rewards = choice is null ? quest.Rewards : [.. quest.Rewards, choice];
        var receipt = new QuestReceipt(quest, rewards, doubled, [.. rewards.OfType<ItemReward>().SelectMany(item => GrantsOf(item, doubled, now))]);
        var claim = await store.ClaimAsync(character.CharacterId, receipt, catalog, clock, now, cancellationToken).ConfigureAwait(false);
        if (claim.Progress is not { } progress)
        {
            return Refuse(session, slot, quest.Id, claim.Outcome);
        }

        LogClaimed(logger, session.Id, character.CharacterId, quest.Id, doubled);
        SendClaim(session, slot, receipt, choice, claim);
        rooms.KeepProgress(session, character.WithProgress(progress), claim.LevelBefore);
        return claim.Outcome;
    }

    private QuestClaimOutcome Refuse(ClientSession session, byte slot, uint questId, QuestClaimOutcome outcome)
    {
        LogClaimRefused(logger, session.Id, questId, slot, outcome);
        session.Send(new QrReward(
            slot, questId, outcome == QuestClaimOutcome.InventoryFull ? QuestRewardStatus.InventoryFull : QuestRewardStatus.Failed, Choice: null));
        return outcome;
    }

    // The answer goes first: the client works out experience that rises with the level from
    // the level it holds, which the rest changes.
    private void SendClaim(ClientSession session, byte slot, QuestReceipt receipt, QuestRewardDefinition? choice, QuestClaim claim)
    {
        session.Send(new QrReward(slot, receipt.Quest.Id, QuestRewardStatus.Given, choice is null ? null : ClientQuests.RewardOf(choice)));
        var progress = claim.Progress!.Value;
        if (receipt.Rewards.Any(reward => reward is ExperienceReward or LevelExperienceReward))
        {
            var bar = LevelTable.BarAt(progress.Level)!.Value;
            session.Send(new PcUpdateExp(slot, progress.Level, progress.Experience, bar.Floor, bar.Ceiling));
        }

        if (receipt.Rewards.Any(reward => reward is GoldReward))
        {
            session.Send(PcUpdateMoney.GoldOf(slot, progress.Gold));
        }

        foreach (var update in ClientInventory.UpdatesOf(slot, claim.Items, claim.Changed, clock))
        {
            session.Send(update);
        }

        news.Send(session, slot, new QuestGains(claim.Quests!, claim.LevelBefore, []));
    }

    // What an item reward gives. Doubled, a stack is twice as large, and something to wear,
    // which does not stack, comes twice.
    private IEnumerable<ItemGrant> GrantsOf(ItemReward item, bool doubled, DateTimeOffset now)
    {
        var definition = itemTable.Find(item.ItemId);
        var isWorn = definition?.Part is not null;
        DateTimeOffset? expiresAt = item.Days is { } days ? now.AddDays(days) : null;
        for (var given = 0; given < (doubled && isWorn ? 2 : 1); given++)
        {
            yield return new ItemGrant(
                item.ItemId,
                doubled && !isWorn ? (ushort)(item.Quantity * 2) : item.Quantity,
                Days: null,
                WornAs: null,
                Variant1: 0,
                Variant2: 0,
                Variant3: 0,
                definition?.Type == ItemType.BingoMaterial ? InventoryKind.Bingo : InventoryKind.Items,

                // A quest already done gives its reward, however long the host makes it last.
                expiresAt >= InventoryRules.LastExpiry ? InventoryRules.LastExpiry.AddSeconds(-1) : expiresAt,
                abilities.Roll(item.ItemId));
        }
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Connection {ConnectionId}: character {CharacterId} has quest {QuestId}, which is not among those the server offers; not sent")]
    private static partial void LogUnknownQuest(ILogger logger, long connectionId, uint characterId, uint questId);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Connection {ConnectionId}: character {CharacterId} dropped quest {QuestId}")]
    private static partial void LogDropped(ILogger logger, long connectionId, uint characterId, uint questId);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Connection {ConnectionId} asked to drop quest {QuestId} of the character in slot {Slot}, which it cannot; refused")]
    private static partial void LogDropRefused(ILogger logger, long connectionId, uint questId, byte slot);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Connection {ConnectionId} reported emotion {Emotion} for quest {QuestId} of the character in slot {Slot}; not counted")]
    private static partial void LogEmotionNotCounted(ILogger logger, long connectionId, QuestEmotion emotion, uint questId, byte slot);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Connection {ConnectionId}: character {CharacterId} was given the reward of quest {QuestId}, doubled: {Doubled}")]
    private static partial void LogClaimed(ILogger logger, long connectionId, uint characterId, uint questId, bool doubled);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Connection {ConnectionId} asked for the reward of quest {QuestId} of the character in slot {Slot}; refused: {Outcome}")]
    private static partial void LogClaimRefused(ILogger logger, long connectionId, uint questId, byte slot, QuestClaimOutcome outcome);
}
