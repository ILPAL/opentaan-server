using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Matches;
using OpenTaan.GameServer.Rooms;
using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol.Characters;
using OpenTaan.Protocol.Guilds;

namespace OpenTaan.GameServer.Guilds;

/// <summary>What a player asks about guilds, which its client sends on the messenger.</summary>
/// <remarks>
/// Until one request is answered the client sends no other, and it never asks again, so
/// each gets exactly one answer, whatever fails. The answer goes on the game connection,
/// which lives as long as the login, and is sought for as long as it can arrive, even past
/// a messenger lost meanwhile.
/// </remarks>
public sealed partial class GuildHandlers(
    GuildSystem guilds,
    MatchPayouts payouts,
    ICharacterStore characters,
    RoomDirectory rooms,
    ILogger<GuildHandlers> logger)
{
    // The slot of a connection's first character, the only one whose guild its client has.
    private const byte FirstSlot = 0;

    /// <summary>Founds a guild for the player's first character, for the gold it costs.</summary>
    internal async ValueTask MakeAsync(ClientSession primary, uint characterId, PqMakeGuild request)
    {
        // What is left of the gold is told in the order of every other change to it.
        var outcome = await TryAsync(primary, characterId, nameof(PqMakeGuild), null, closing => payouts.InProgressOrderAsync(async () =>
        {
            var founding = await guilds.FoundAsync(primary, characterId, request.GuildName, closing).ConfigureAwait(false);
            if (founding.GoldLeft is { } gold)
            {
                primary.Send(PcUpdateMoney.GoldOf(FirstSlot, gold));
            }

            return founding.Outcome;
        }, closing)).ConfigureAwait(false);

        primary.Send(new PrMakeGuild(outcome switch
        {
            GuildOutcome.Done => MakeGuildResult.Made,
            GuildOutcome.LevelTooLow => MakeGuildResult.LevelTooLow,
            GuildOutcome.NotEnoughGold => MakeGuildResult.NotEnoughGold,
            GuildOutcome.NameTaken or GuildOutcome.InvalidName => MakeGuildResult.NameTaken,
            GuildOutcome.InGuildAlready => MakeGuildResult.AlreadyInGuild,
            _ => MakeGuildResult.Failed,
        }));

        if (outcome == GuildOutcome.Done)
        {
            await ShowGuildNameAsync(characterId).ConfigureAwait(false);
        }
    }

    /// <summary>Invites a character into the guild of the player's first.</summary>
    internal async ValueTask InviteAsync(ClientSession primary, uint characterId, PqInvitingGuild request)
    {
        var result = await TryAsync(primary, characterId, nameof(PqInvitingGuild), null,
            closing => guilds.InviteAsync(primary, characterId, request, closing)).ConfigureAwait(false);
        primary.Send(new PrInvitingGuild(result ?? InviteToGuildResult.Failed));
    }

    /// <summary>Takes a player's answer to an invitation, the one thing here its client waits for no answer to.</summary>
    internal async ValueTask AnswerAsync(ClientSession primary, uint characterId, PaInvitingGuild answer)
    {
        if (await TryAsync(primary, characterId, nameof(PaInvitingGuild), null,
                closing => guilds.AnswerAsync(primary, characterId, answer, closing)).ConfigureAwait(false) == true)
        {
            await ShowGuildNameAsync(characterId).ConfigureAwait(false);
        }
    }

    /// <summary>Takes a character out of the player's guild: its first character, which leaves, or another member, which it expels.</summary>
    internal async ValueTask QuitAsync(ClientSession primary, uint characterId, PqQuitGuild request)
    {
        var leaves = request.CharacterId == characterId;
        var outcome = await TryAsync(primary, characterId, nameof(PqQuitGuild), request.CharacterId, closing => leaves
            ? guilds.LeaveGuildAsync(characterId, closing)
            : guilds.ExpelAsync(characterId, request.CharacterId, closing)).ConfigureAwait(false);
        var isOut = outcome is GuildOutcome.Done or GuildOutcome.Closed;
        primary.Send(new PrQuitGuild(outcome switch
        {
            _ when isOut => leaves ? QuitGuildResult.Left : QuitGuildResult.Expelled,

            // The client has no message for a master who must hand its guild over first. This is the nearest.
            GuildOutcome.MustHandOver or GuildOutcome.IsMaster => QuitGuildResult.IsMaster,
            GuildOutcome.NotAllowed => QuitGuildResult.NotAllowed,
            _ => QuitGuildResult.Failed,
        }, request.CharacterId));

        if (isOut)
        {
            await ShowGuildNameAsync(request.CharacterId).ConfigureAwait(false);
        }

        if (outcome == GuildOutcome.Closed)
        {
            // The guilds below it have moved up a place.
            await ShowStandingsAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Moves a member of the player's guild one grade up or down.</summary>
    internal async ValueTask ChangeGradeAsync(ClientSession primary, uint characterId, PqGuildMemberGrade request)
    {
        var outcome = await TryAsync(primary, characterId, nameof(PqGuildMemberGrade), request.CharacterId,
            closing => guilds.ChangeGradeAsync(characterId, request.CharacterId, request.Promote, closing)).ConfigureAwait(false);
        primary.Send(new PrGuildMemberGrade(outcome switch
        {
            GuildOutcome.Done => GuildMemberGradeResult.Changed,
            GuildOutcome.OnlyMasterIsHigher => GuildMemberGradeResult.OnlyMasterIsHigher,
            _ => GuildMemberGradeResult.Failed,
        }));
    }

    /// <summary>Hands the player's guild over to another member.</summary>
    internal async ValueTask HandOverAsync(ClientSession primary, uint characterId, PqSetGuildMaster request)
    {
        var outcome = await TryAsync(primary, characterId, nameof(PqSetGuildMaster), request.CharacterId,
            closing => guilds.HandOverAsync(characterId, request.CharacterId, closing)).ConfigureAwait(false);
        primary.Send(new PrSetGuildMaster(outcome == GuildOutcome.Done ? SetGuildMasterResult.HandedOver : SetGuildMasterResult.Failed));
    }

    /// <summary>Changes the notice of the player's guild. The client has no message for a refusal, and shows the old notice.</summary>
    internal async ValueTask SetNoticeAsync(ClientSession primary, uint characterId, PqSetGuildMessage request)
    {
        await TryAsync(primary, characterId, nameof(PqSetGuildMessage), null,
            closing => guilds.SetNoticeAsync(characterId, request.Notice, closing)).ConfigureAwait(false);
        primary.Send(new PrSetGuildMessage());
    }

    // Does what a request asks for, about another member or none, and logs what came of it
    // but nothing the player typed. Null when it failed, which is then answered.
    private async ValueTask<T?> TryAsync<T>(
        ClientSession primary, uint characterId, string packet, uint? memberId, Func<CancellationToken, ValueTask<T>> work)
        where T : struct
    {
        var closing = primary.Closing;
        try
        {
            var outcome = await work(closing).ConfigureAwait(false);
            LogDone(logger, primary.Id, packet, characterId, memberId, outcome);
            return outcome;
        }
        catch (Exception exception) when (!closing.IsCancellationRequested)
        {
            LogFailed(logger, exception, primary.Id, packet, characterId);
            return null;
        }
    }

    private async ValueTask ShowStandingsAsync()
    {
        try
        {
            await guilds.ShowStandingsAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            // The next match or guild that changes them shows them.
            LogStandingsNotShown(logger, exception);
        }
    }

    // Shows everyone who sees the character, in the lobby or a room, the guild it is in now.
    // Read and shown in the order of what matches pay, so no level it has passed is shown again.
    private async ValueTask ShowGuildNameAsync(uint characterId)
    {
        if (guilds.PlayerOf(characterId) is not { } session)
        {
            return;
        }

        var closing = session.Closing;
        try
        {
            await payouts.InProgressOrderAsync(async () =>
            {
                var character = await characters.FindByIdAsync(characterId, closing).ConfigureAwait(false);
                if (character is not null)
                {
                    rooms.Refresh(session, character);
                }

                return character;
            }, closing).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested)
        {
            // Its player is gone, and no one sees it any more.
        }
        catch (Exception exception)
        {
            // The change is kept, and its player answered: others see it when they next see the character.
            LogNotShown(logger, exception, characterId);
        }
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Connection {ConnectionId} sent {Packet} for character {CharacterId}, about member {MemberId}: {Outcome}")]
    private static partial void LogDone(ILogger logger, long connectionId, string packet, uint characterId, uint? memberId, object outcome);

    [LoggerMessage(Level = LogLevel.Error,
        Message = "Connection {ConnectionId} sent {Packet} for character {CharacterId}, which failed; it was answered so")]
    private static partial void LogFailed(ILogger logger, Exception exception, long connectionId, string packet, uint characterId);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "The guild of character {CharacterId} could not be shown to those who see the character")]
    private static partial void LogNotShown(ILogger logger, Exception exception, uint characterId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A guild closed, and the places of the others could not be shown to their members")]
    private static partial void LogStandingsNotShown(ILogger logger, Exception exception);
}
