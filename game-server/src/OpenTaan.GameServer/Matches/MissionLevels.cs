using OpenTaan.Protocol.Matches;

namespace OpenTaan.GameServer.Matches;

/// <summary>What a request for a mission level leads to.</summary>
public enum LevelAnswer
{
    /// <summary>The level is the next one: it begins, and everyone in the match is told.</summary>
    Announce,

    /// <summary>The last level ran and the client has no next one: the mission is cleared.</summary>
    Clear,

    /// <summary>Nothing: a copy of a request already answered, or a level the mission cannot reach now.</summary>
    Ignore,
}

/// <summary>Which of a mission's levels runs, and which a client may ask for next.</summary>
/// <remarks>
/// <para>
/// Every client asks for every level: for the first once it has loaded the match, for each
/// next one once its own count of the enemies killed reaches the level's target, and for
/// <see cref="PqGameSessionStartMissionLevel.NoNextLevel"/> once the mission has no next
/// one. So only the next level begins, once, and a mission is cleared only while its last
/// level runs; every other request, the copies from the other clients among them, changes
/// nothing. Announcing a level twice would restart its opening on every client.
/// </para>
/// <para>
/// The server cannot count the kills itself: they happen in each client's play of a shot.
/// What it can hold every client to is the order of the levels, and their number, which
/// the client's own copy of the mission sets. Whether a level's enemies take turns is taken
/// from the request that began it, and so is how many turns it allows, unless the server has
/// the mission's file: every client's copy of the mission says the same, and counts the same
/// characters, those that started the match.
/// </para>
/// </remarks>
/// <param name="count">How many levels the mission has.</param>
/// <param name="turnLimits">How many turns each level allows, in order, where the server knows; see <see cref="MissionTurnLimits"/>.</param>
public sealed class MissionLevels(byte count, IReadOnlyList<uint>? turnLimits = null)
{
    /// <summary>How many levels the mission has.</summary>
    public byte Count { get; } = count;

    /// <summary>The level running, from 1, or 0 before the first begins.</summary>
    public byte Current { get; private set; }

    /// <summary>Whether the enemies of the level running take a turn after every shot.</summary>
    public bool WantsEnemyTurns { get; private set; }

    /// <summary>
    /// How many turns the level running allows, the server's own number where it has one and
    /// otherwise the request's; or null while none runs, or when neither gives one.
    /// </summary>
    public uint? TurnLimit { get; private set; }

    /// <summary>
    /// What <paramref name="request"/> leads to. A level that begins becomes <see cref="Current"/>,
    /// and only then is what the request says of the level kept.
    /// </summary>
    /// <param name="request">The request for a level.</param>
    /// <param name="reason">Why the request changes nothing, for the log, when it does not.</param>
    public LevelAnswer Ask(PqGameSessionStartMissionLevel request, out string? reason)
    {
        ArgumentNullException.ThrowIfNull(request);

        var level = request.Level;
        if (level == PqGameSessionStartMissionLevel.NoNextLevel)
        {
            reason = Current == Count ? null : $"the mission was cleared at level {Current} of its {Count}";
            return reason is null ? LevelAnswer.Clear : LevelAnswer.Ignore;
        }

        if (level != Current + 1 || level > Count)
        {
            reason = level <= Current
                ? $"level {level} has begun already"
                : $"level {level} was asked for while level {Current} of {Count} runs";
            return LevelAnswer.Ignore;
        }

        Current = level;
        WantsEnemyTurns = request.WantsEnemyTurns;
        TurnLimit = turnLimits is not null ? turnLimits[level - 1]
            : request.TurnLimit is 0 or PqGameSessionStartMissionLevel.NoValue ? null
            : request.TurnLimit;
        reason = null;
        return LevelAnswer.Announce;
    }
}
