namespace OpenTaan.Protocol.Friends;

/// <summary>The result shown when a friend request is made or answered.</summary>
public enum AddFriendResult : byte
{
    Success = 0,
    Pending = 1,
    AlreadyFriends = 2,
    SelfAdd = 3,
    Rejected = 4,
    ListFull = 5,

    /// <summary>
    /// The client's one message that the friend could not be added: for a name no character
    /// has, and for a request that could not be carried out.
    /// </summary>
    Failed = 6,
}
