namespace OpenTaan.Protocol.Quests;

/// <summary>How a request to drop a quest went.</summary>
public enum QuestAbandonStatus : byte
{
    /// <summary>The quest was dropped.</summary>
    Dropped = 0,

    /// <summary>The client says a quest received today can be dropped a day later.</summary>
    Refused = 1,
}
