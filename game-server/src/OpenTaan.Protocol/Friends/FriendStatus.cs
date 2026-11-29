namespace OpenTaan.Protocol.Friends;

/// <summary>How the relationship is shown in its owner's friend list.</summary>
public enum FriendStatus : byte
{
    Normal = 0,
    PendingOutgoing = 4,
    PendingIncoming = 5,
    Blocked = 6,
}
