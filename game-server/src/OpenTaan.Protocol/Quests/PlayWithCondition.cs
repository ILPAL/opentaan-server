namespace OpenTaan.Protocol.Quests;

/// <summary>Who a character must play a match with for it to count.</summary>
/// <remarks>
/// The server must not send <see cref="GuildMate"/>. If the character has no guild,
/// the client crashes looking it up as it opens the result screen after a match.
/// </remarks>
public enum PlayWithCondition : uint
{
    /// <summary>A friend.</summary>
    Friend = 1,

    /// <summary>A member of the same guild.</summary>
    GuildMate = 2,

    /// <summary>The character the objective names.</summary>
    Character = 3,
}
