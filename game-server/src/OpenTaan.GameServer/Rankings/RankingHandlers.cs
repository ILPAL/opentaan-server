using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol;
using OpenTaan.Protocol.Rankings;

namespace OpenTaan.GameServer.Rankings;

/// <summary>What a player's ranking page asks, which its client sends on the messenger.</summary>
/// <remarks>
/// <para>
/// The answers go on the game connection, which lives as long as the login: the client takes
/// them from either, and in the order they are sent. A request the store fails is logged, and
/// answered as if there were nothing to show, so that the page never keeps waiting.
/// </para>
/// <para>
/// There are no teams to rank. The client asks for how many pages of them there are whenever the
/// page opens, and searches for a team with the same request as for a character, so those two
/// are answered; what only its tab for teams asks is dropped, as nothing waits for it.
/// </para>
/// </remarks>
public sealed partial class RankingHandlers(IRankingStore rankings, ICharacterStore characters, ILogger<RankingHandlers> logger)
{
    /// <summary>Says how many pages a ranking has.</summary>
    internal async ValueTask CountPagesAsync(ClientSession primary, PqRankingTotal request)
    {
        var first = request.Kind == RankingKind.Characters
            ? await PageAsync(primary, nameof(PqRankingTotal), 0).ConfigureAwait(false)
            : null;
        primary.Send(new PrRankingTotal(request.Kind, first?.Pages ?? 0));
    }

    /// <summary>Shows the player the place of <paramref name="characterId"/>, its first character, whichever the request names.</summary>
    internal async ValueTask ShowOwnPlaceAsync(ClientSession primary, uint characterId)
    {
        var own = await TryAsync(primary, nameof(PqGetUserRank), closing => rankings.FindAsync(characterId, closing)).ConfigureAwait(false);
        primary.Send(own is null
            ? new PrGetUserRank(0, new UserRank(UserRank.NotRanked, string.Empty, 0, characterId, 0, 0), 0)
            : new PrGetUserRank(0, RowOf(own), own.Page));
    }

    /// <summary>Shows a page, or the last one for any past it.</summary>
    internal async ValueTask ShowPageAsync(ClientSession primary, PqGetUserRanking request)
    {
        if (await PageAsync(primary, nameof(PqGetUserRanking), request.Page).ConfigureAwait(false) is { } page)
        {
            Send(primary, page);
        }
        else
        {
            primary.Send(new PrGetUserRanking(0, []));
        }
    }

    /// <summary>Finds a character by name or by place, and shows the page it is on with its row marked.</summary>
    internal async ValueTask SearchAsync(ClientSession primary, PqUserRankingSearch request)
    {
        if (request.By is RankingSearchBy.TeamName or RankingSearchBy.TeamPlace)
        {
            primary.Send(new PrTeamRankingSearch(RankingSearchResult.NotFound, 0));
            return;
        }

        var found = await TryAsync(primary, nameof(PqUserRankingSearch), closing => FindAsync(request, closing)).ConfigureAwait(false);
        if (found is null)
        {
            primary.Send(new PrUserRankingSearch(
                request.By == RankingSearchBy.CharacterPlace ? RankingSearchResult.NoSuchPlace : RankingSearchResult.NotFound, 0));
            return;
        }

        // The client marks the row of the page it has, so the page goes first.
        Send(primary, found.Page);
        primary.Send(new PrUserRankingSearch(RankingSearchResult.Found, found.Row));
    }

    /// <summary>Shows a character of the ranking: how it was ranked, and otherwise as it is now.</summary>
    internal async ValueTask ShowCharacterAsync(ClientSession primary, PqRankUserInfo request)
    {
        var character = await TryAsync(primary, nameof(PqRankUserInfo),
            closing => characters.FindByIdAsync(request.CharacterId, closing)).ConfigureAwait(false);
        if (character is null)
        {
            primary.Send(PrRankUserInfo.NotFound);
            return;
        }

        // The place and the experience are those of the ranking already, and the level goes with them.
        var info = character.Info;
        primary.Send(new PrRankUserInfo(
            info.RankPlacement > 0 ? info with { Level = LevelTable.LevelOf(info.RankScore) } : info,
            character.Appearance,
            TeamName: string.Empty,
            TeamScore: 0));
    }

    // The page the character is on and its row there, or null when it is not in the ranking. An
    // update made between the two reads can have moved it to another page, where the client
    // could not mark it.
    private async ValueTask<FoundRow?> FindAsync(PqUserRankingSearch request, CancellationToken cancellationToken)
    {
        var found = request.By switch
        {
            RankingSearchBy.CharacterName => await rankings.FindByNameAsync(request.Name.Trim(), cancellationToken).ConfigureAwait(false),
            RankingSearchBy.CharacterPlace => await rankings.FindByPlaceAsync(request.Place, cancellationToken).ConfigureAwait(false),
            _ => null,
        };
        if (found is null)
        {
            return null;
        }

        var page = await rankings.PageAsync(found.Page, cancellationToken).ConfigureAwait(false);
        var row = page.Rows.Select(character => character.CharacterId).ToList().IndexOf(found.CharacterId);
        return row < 0 ? null : new FoundRow(page, (byte)row);
    }

    // How many pages there are goes ahead of each: an update can change it while the client has
    // the ranking open, and the client writes it after the number of the page as that arrives.
    private static void Send(ClientSession primary, RankingPage page)
    {
        primary.Send(new PrRankingTotal(RankingKind.Characters, page.Pages));
        primary.Send(new PrGetUserRanking(page.Page, [.. page.Rows.Select(RowOf)]));
    }

    private static UserRank RowOf(RankedCharacter character) => new(
        character.Place, character.Name, character.PlacesGained, character.CharacterId, character.Experience, character.Level);

    private ValueTask<RankingPage?> PageAsync(ClientSession primary, string request, uint page) =>
        TryAsync<RankingPage>(primary, request, async closing => await rankings.PageAsync(page, closing).ConfigureAwait(false));

    // What the store gives, or null when it fails, which is logged unless the login has ended.
    private async ValueTask<T?> TryAsync<T>(ClientSession primary, string request, Func<CancellationToken, ValueTask<T?>> read)
        where T : class
    {
        var closing = primary.Closing;
        try
        {
            return await read(closing).ConfigureAwait(false);
        }
        catch (Exception exception) when (!closing.IsCancellationRequested)
        {
            LogFailed(logger, exception, primary.Id, request);
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Connection {ConnectionId}: {Request} failed, as the ranking could not be read; it was answered with nothing to show")]
    private static partial void LogFailed(ILogger logger, Exception exception, long connectionId, string request);

    private sealed record FoundRow(RankingPage Page, byte Row);
}
