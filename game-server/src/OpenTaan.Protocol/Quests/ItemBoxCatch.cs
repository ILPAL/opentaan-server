namespace OpenTaan.Protocol.Quests;

/// <summary>How an item box must be caught for a quest.</summary>
public enum ItemBoxCatch : byte
{
    /// <summary>By a ghost.</summary>
    Ghost = 0,

    /// <summary>With a shot.</summary>
    Shot = 1,

    /// <summary>In the card game.</summary>
    CardGame = 2,
}
