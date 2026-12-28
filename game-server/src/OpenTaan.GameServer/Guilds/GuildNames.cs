using OpenTaan.GameServer.Characters;

namespace OpenTaan.GameServer.Guilds;

/// <summary>
/// The rules the client applies to a new guild's name, applied again here because a
/// modified client need not apply them at all.
/// </summary>
/// <remarks>
/// The characters allowed are those of a character's name, and two names are one as two
/// characters' names are; see <see cref="CharacterNames"/>. Only the greatest length differs.
/// </remarks>
public static class GuildNames
{
    /// <summary>The fewest UTF-16 code units a name can have.</summary>
    public const int MinimumLength = CharacterNames.MinimumLength;

    /// <summary>The most UTF-16 code units a name can have.</summary>
    public const int MaximumLength = 18;

    /// <summary>Whether <paramref name="name"/> is a name the client would send.</summary>
    public static bool IsValid(string? name) =>
        name is { Length: >= MinimumLength and <= MaximumLength } && name.All(CharacterNames.IsAllowed);
}
