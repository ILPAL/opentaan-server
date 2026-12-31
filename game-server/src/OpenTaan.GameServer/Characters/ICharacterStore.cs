using OpenTaan.GameServer.Matches;

namespace OpenTaan.GameServer.Characters;

/// <summary>Where characters are kept. Shared by every connection.</summary>
/// <remarks>
/// An account has at most one character: the client offers to create one only for an
/// account with none, and the store holds every caller to the same rule.
/// </remarks>
public interface ICharacterStore
{
    /// <summary>The characters of an account, oldest first. Empty when it has none.</summary>
    ValueTask<IReadOnlyList<Character>> FindByAccountAsync(uint accountId, CancellationToken cancellationToken);

    /// <summary>The character with this id, whoever plays it and whether or not it is online, or null when there is none.</summary>
    ValueTask<Character?> FindByIdAsync(uint characterId, CancellationToken cancellationToken);

    /// <summary>Whether a character already has this name, compared as <see cref="CharacterNames.Comparer"/> does.</summary>
    ValueTask<bool> IsNameTakenAsync(string name, CancellationToken cancellationToken);

    /// <summary>
    /// Creates a character for an account, in one step with the checks that its name is
    /// free and the account has no character, so of two creations at once at most one
    /// takes a name.
    /// </summary>
    /// <param name="accountId">The account the character is for.</param>
    /// <param name="name">The character's name. Its rules are checked by the caller.</param>
    /// <param name="build">Builds the character from the id the store gives it.</param>
    /// <param name="cancellationToken">Cancels the creation.</param>
    ValueTask<CharacterCreation> CreateAsync(
        uint accountId,
        string name,
        Func<uint, Character> build,
        CancellationToken cancellationToken);

    /// <summary>
    /// Deletes a character, if it belongs to <paramref name="accountId"/>, and frees its
    /// name. Returns whether it was deleted.
    /// </summary>
    ValueTask<bool> DeleteAsync(uint accountId, uint characterId, CancellationToken cancellationToken);

    /// <summary>Attempts deletion, and says what keeps a character that must first leave its guild or its soul mate.</summary>
    async ValueTask<CharacterDeletion> DeleteWithStatusAsync(uint accountId, uint characterId, CancellationToken cancellationToken) =>
        await DeleteAsync(accountId, characterId, cancellationToken).ConfigureAwait(false)
            ? CharacterDeletion.Deleted : CharacterDeletion.NotOwned;

    /// <summary>
    /// Records that a character finished the tutorial. Returns whether that is news:
    /// false when it was already recorded, or there is no such character.
    /// </summary>
    ValueTask<bool> FinishTutorialAsync(uint characterId, CancellationToken cancellationToken);

    /// <summary>
    /// Keeps a match that has ended, and pays each character that started it what the
    /// record says: its experience, gold and medals added, and the match counted as won or lost.
    /// Keeps each result-card offer with that payment, without crediting the card yet.
    /// Credits eligible soulmate pairs and their characters, and the guilds the characters are in then, in the
    /// same transaction as the first match payment. Counts that payment towards the character's
    /// quests before giving it those due when the match ended.
    /// </summary>
    /// <remarks>
    /// Each character is paid for a match once, however many times the match is kept and
    /// however many keep it at once, and all of it is paid or none. A character the store no
    /// longer has is not paid, and the rest still are.
    /// </remarks>
    /// <returns>The progress of each of the match's characters the store has, as it is kept now, by character id.</returns>
    ValueTask<IReadOnlyDictionary<uint, CharacterProgress>> KeepMatchAsync(MatchRecord match, CancellationToken cancellationToken);

    /// <summary>
    /// Keeps a character's successful result-card pick and credits the offer kept with its
    /// match, in one step. A repeated pick credits nothing again.
    /// </summary>
    /// <remarks>
    /// The match must already have been kept, including its card offers. A card picked by
    /// another character in that match cannot be picked again. The character's wins,
    /// losses and medals do not change. Its offer remains recorded if the character was deleted.
    /// </remarks>
    /// <returns>The character's progress as kept now, or null if it no longer exists.</returns>
    ValueTask<CharacterProgress?> KeepCardAsync(
        Guid matchId,
        uint characterId,
        byte cardIndex,
        CancellationToken cancellationToken);
}

/// <summary>How a character deletion ended.</summary>
public enum CharacterDeletion
{
    Deleted,
    NotOwned,
    HasSoulMate,
    InGuild,
    InGuildAndHasSoulMate,
}

/// <summary>What a character has with others that it must end before it can be deleted.</summary>
internal readonly record struct CharacterTies(bool InGuild, bool HasSoulMate)
{
    /// <summary>Why the character is not deleted, or null when nothing keeps it.</summary>
    public CharacterDeletion? Refusal => (InGuild, HasSoulMate) switch
    {
        (true, true) => CharacterDeletion.InGuildAndHasSoulMate,
        (true, false) => CharacterDeletion.InGuild,
        (false, true) => CharacterDeletion.HasSoulMate,
        _ => null,
    };
}

/// <summary>How a creation ended.</summary>
/// <param name="Outcome">Whether the character was created, and if not, why.</param>
/// <param name="Character">The character created, or null.</param>
public sealed record CharacterCreation(CharacterCreationOutcome Outcome, Character? Character);

/// <summary>Whether a character was created, and if not, why.</summary>
public enum CharacterCreationOutcome
{
    /// <summary>The character was created.</summary>
    Created,

    /// <summary>Another character has the name.</summary>
    NameTaken,

    /// <summary>The account already has its character.</summary>
    AccountHasCharacter,
}
