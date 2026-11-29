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
    TargetNotFound = 6,
}
