namespace OpenTaan.Protocol.Friends;

/// <summary>How the client marks an entry of a friend list, for the character whose list it is.</summary>
/// <remarks>
/// The client marks 5 as it marks <see cref="Blocked"/>. It has one mark for a request nobody
/// has answered yet, whichever of the two made it.
/// </remarks>
public enum FriendStatus : byte
{
    /// <summary>A friend: no mark.</summary>
    Normal = 0,

    /// <summary>A friend the character has blocked, whom the client offers to unblock.</summary>
    Blocked = 4,

    /// <summary>One of the two has asked the other, who has not answered yet: shown as waiting.</summary>
    Pending = 6,
}
