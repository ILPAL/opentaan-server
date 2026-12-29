using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol.Agents;

namespace OpenTaan.GameServer.Characters;

/// <summary>Shows any character to any player who asks, as it is kept, whether or not it is online.</summary>
public sealed partial class UserInfoHandlers(ICharacterStore characters, ILogger<UserInfoHandlers> logger)
{
    /// <summary>
    /// Answers <paramref name="request"/>, which came on <paramref name="primary"/>'s messenger,
    /// on <paramref name="primary"/> itself.
    /// </summary>
    /// <remarks>
    /// The client asks again only once a request is answered, so each gets exactly one answer,
    /// as not found when the store fails. The client takes the answer from either connection.
    /// The game connection lives as long as the login, so the answer is sought and sent for as
    /// long as it can arrive, even past a messenger lost while the store is read.
    /// </remarks>
    internal async ValueTask ShowAsync(ClientSession primary, PqUserInfo request)
    {
        var closing = primary.Closing;
        PrUserInfo answer;
        try
        {
            answer = await characters.FindByIdAsync(request.CharacterId, closing).ConfigureAwait(false) is { } character
                ? new PrUserInfo(character.Info, character.Appearance, TeamName: string.Empty, TeamScore: 0)
                : PrUserInfo.NotFound;
        }
        catch (Exception exception) when (!closing.IsCancellationRequested)
        {
            LogFailed(logger, exception, primary.Id, request.CharacterId);
            answer = PrUserInfo.NotFound;
        }

        primary.Send(answer);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Connection {ConnectionId} asked to see character {CharacterId}, which could not be read; it was answered as not found")]
    private static partial void LogFailed(ILogger logger, Exception exception, long connectionId, uint characterId);
}
