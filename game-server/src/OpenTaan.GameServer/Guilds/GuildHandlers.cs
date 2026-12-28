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
        var closing = primary.Closing;
        GuildOutcome? outcome = null;
        try
        {
            // What is left of the gold is told in the order of every other change to it.
            outcome = await payouts.InProgressOrderAsync(async () =>
            {
                var founding = await guilds.FoundAsync(primary, characterId, request.GuildName, closing).ConfigureAwait(false);
                if (founding.GoldLeft is { } gold)
                {
                    primary.Send(PcUpdateMoney.GoldOf(FirstSlot, gold));
                    LogFounded(logger, primary.Id, characterId, founding.Guild!.GuildId, request.GuildName);
                }

                return founding.Outcome;
            }, closing).ConfigureAwait(false);
        }
        catch (Exception exception) when (!closing.IsCancellationRequested)
        {
            LogFailed(logger, exception, primary.Id, nameof(PqMakeGuild), characterId);
        }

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
            await ShowGuildNameAsync(primary, characterId, closing).ConfigureAwait(false);
        }
    }

    // Shows everyone who sees the character, in the lobby or a room, the guild it is in now.
    private async ValueTask ShowGuildNameAsync(ClientSession session, uint characterId, CancellationToken cancellationToken)
    {
        try
        {
            if (await characters.FindByIdAsync(characterId, cancellationToken).ConfigureAwait(false) is { } character)
            {
                rooms.Refresh(session, character);
            }
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // The guild is kept, and the player answered: others see its name when they next see the character.
            LogNotShown(logger, exception, characterId);
        }
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Connection {ConnectionId} founded guild {GuildId}, {GuildName}, with character {CharacterId}")]
    private static partial void LogFounded(ILogger logger, long connectionId, uint characterId, uint guildId, string guildName);

    [LoggerMessage(Level = LogLevel.Error,
        Message = "Connection {ConnectionId} sent {Packet} for character {CharacterId}, which failed; it was answered so")]
    private static partial void LogFailed(ILogger logger, Exception exception, long connectionId, string packet, uint characterId);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "The guild of character {CharacterId} could not be shown to those who see the character")]
    private static partial void LogNotShown(ILogger logger, Exception exception, uint characterId);
}
