namespace OpenTaan.GameServer.Rankings;

/// <summary>Where the ranking of characters is kept. Shared by every connection.</summary>
/// <remarks>
/// The ranking says what its last update found: a character's place, level and experience in it
/// stay as they are until the next one, so its order always agrees with the numbers in it. Only
/// names are those the characters have now.
/// </remarks>
public interface IRankingStore
{
    /// <summary>
    /// Ranks every character again, unless that was done at <paramref name="due"/> or since, in
    /// one step: of several who ask for the same update at once, one makes it.
    /// </summary>
    /// <remarks>
    /// The higher level comes first, then the more experience, force medals, kill medals and
    /// support medals, in that order, and of two characters with as many of each the older.
    /// </remarks>
    /// <param name="due">When the update was due, a time that has passed.</param>
    /// <param name="cancellationToken">Cancels the update, which then changes nothing.</param>
    /// <returns>Whether this call made the update.</returns>
    ValueTask<bool> UpdateAsync(DateTimeOffset due, CancellationToken cancellationToken);

    /// <summary>A page of the ranking, from 0, or the last one for any past it.</summary>
    ValueTask<RankingPage> PageAsync(uint page, CancellationToken cancellationToken);

    /// <summary>A character as it is ranked, or null when it is not.</summary>
    ValueTask<RankedCharacter?> FindAsync(uint characterId, CancellationToken cancellationToken);

    /// <summary>
    /// The ranked character that has this name now, compared as
    /// <see cref="Characters.CharacterNames.Comparer"/> does, or null when there is none.
    /// </summary>
    ValueTask<RankedCharacter?> FindByNameAsync(string name, CancellationToken cancellationToken);

    /// <summary>The character at a place, from 1, or null when there is none.</summary>
    ValueTask<RankedCharacter?> FindByPlaceAsync(uint place, CancellationToken cancellationToken);
}
