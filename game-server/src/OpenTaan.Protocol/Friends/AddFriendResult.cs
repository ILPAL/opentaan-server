namespace OpenTaan.Protocol.Friends;

/// <summary>How a friend request went, as the client tells the one who made it.</summary>
public enum AddFriendResult : byte
{
    /// <summary>The two are friends now.</summary>
    Success = 0,

    /// <summary>The other character is asked, and has not answered yet.</summary>
    Pending = 1,

    /// <summary>No character has the name.</summary>
    NoSuchCharacter = 2,

    /// <summary>The character asked itself.</summary>
    SelfAdd = 3,

    /// <summary>The two are friends already.</summary>
    AlreadyFriends = 4,

    /// <summary>One of the two has as many friends as a list holds.</summary>
    ListFull = 5,

    /// <summary>
    /// The client's one message that the friend could not be added: for a request that could
    /// not be carried out, and for one the other character refused, which the client has no
    /// message of its own for.
    /// </summary>
    Failed = 6,
}
