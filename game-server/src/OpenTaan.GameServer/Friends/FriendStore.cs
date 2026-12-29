using OpenTaan.GameServer.Characters;

namespace OpenTaan.GameServer.Friends;

/// <summary>Each character's durable view of a friendship, independent of its current connection.</summary>
public interface IFriendStore
{
    public const int RecordLimit = 30;

    ValueTask<IReadOnlyList<FriendRecord>> ListAsync(uint ownerCharacterId, CancellationToken cancellationToken);

    ValueTask<FriendChange> RequestAsync(uint ownerCharacterId, string targetName, CancellationToken cancellationToken);

    ValueTask<FriendChange> AdmitAsync(
        uint ownerCharacterId, uint requesterCharacterId, string requesterName, bool accept, CancellationToken cancellationToken);

    ValueTask<FriendChange> DeleteAsync(
        uint ownerCharacterId, uint targetCharacterId, uint recordId, CancellationToken cancellationToken);

    ValueTask<FriendChange> SetBlockedAsync(
        uint ownerCharacterId, uint targetCharacterId, uint recordId, bool blocked, CancellationToken cancellationToken);
}

/// <summary>One row of a friend's list. CharacterId, Name, and Level describe the other character.</summary>
public sealed record FriendRecord(uint RecordId, uint CharacterId, string Name, uint Level, FriendRelationship Relationship);

/// <summary>The relationship from one character's point of view.</summary>
public enum FriendRelationship : byte
{
    Confirmed = 0,
    PendingOutgoing = 4,
    PendingIncoming = 5,
    Blocked = 6,
}

/// <summary>The result of a friend operation and the rows for each side, when available.</summary>
public sealed record FriendChange(FriendOutcome Outcome, FriendRecord? Owner = null, FriendRecord? Other = null);

public enum FriendOutcome
{
    Requested,
    AlreadyPending,
    Confirmed,
    AlreadyConfirmed,
    AlreadyFriends,
    Self,
    Full,
    NotFound,
    Rejected,
    Deleted,
    BlockChanged,
    Invalid,
}

internal sealed record FriendCharacter(uint Id, string Name, uint Level)
{
    public static FriendCharacter From(Character character) => new(character.CharacterId, character.Name, character.Info.Level);

    public FriendRecord Row(uint recordId, FriendRelationship relationship) => new(recordId, Id, Name, Level, relationship);
}

// Both stores make the decision on the same snapshot, held under their respective locks.
internal sealed record FriendPair(
    FriendCharacter Owner,
    FriendCharacter Other,
    FriendRecord? OwnerRecord,
    FriendRecord? OtherRecord,
    int OwnerCount,
    int OtherCount)
{
    public FriendChange Request()
    {
        if (Owner.Id == Other.Id)
        {
            return new FriendChange(FriendOutcome.Self, Other.Row(0, FriendRelationship.Confirmed));
        }

        switch (OwnerRecord?.Relationship)
        {
            case FriendRelationship.Confirmed or FriendRelationship.Blocked:
                return new FriendChange(FriendOutcome.AlreadyFriends, OwnerRecord);

            case FriendRelationship.PendingIncoming:
                return Confirm();

            case FriendRelationship.PendingOutgoing:
                return new FriendChange(FriendOutcome.AlreadyPending, OwnerRecord, OtherRecord);
        }

        if (OwnerCount >= IFriendStore.RecordLimit || OtherCount >= IFriendStore.RecordLimit)
        {
            return Full();
        }

        return new FriendChange(FriendOutcome.Requested,
            Other.Row(0, FriendRelationship.PendingOutgoing), Owner.Row(0, FriendRelationship.PendingIncoming));
    }

    public FriendChange Admit(string requesterName, bool accept)
    {
        if (requesterName.Length > 0 && !CharacterNames.Comparer.Equals(requesterName, Other.Name))
        {
            return new FriendChange(FriendOutcome.Invalid);
        }

        if (OwnerRecord?.Relationship == FriendRelationship.Confirmed)
        {
            return new FriendChange(FriendOutcome.AlreadyConfirmed, OwnerRecord);
        }

        if (OwnerRecord?.Relationship != FriendRelationship.PendingIncoming)
        {
            return new FriendChange(FriendOutcome.Invalid);
        }

        if (!accept)
        {
            return new FriendChange(FriendOutcome.Rejected, OwnerRecord, OtherRecord);
        }

        return OwnerCount > IFriendStore.RecordLimit || OtherCount > IFriendStore.RecordLimit ? Full() : Confirm();
    }

    public FriendChange Delete(uint recordId) => OwnerRecord?.RecordId == recordId
        ? new FriendChange(FriendOutcome.Deleted, OwnerRecord, OtherRecord)
        : new FriendChange(FriendOutcome.Invalid);

    public FriendChange SetBlocked(uint recordId, bool blocked) =>
        OwnerRecord?.RecordId == recordId && OwnerRecord.Relationship is FriendRelationship.Confirmed or FriendRelationship.Blocked
            ? new FriendChange(FriendOutcome.BlockChanged,
                OwnerRecord with { Relationship = blocked ? FriendRelationship.Blocked : FriendRelationship.Confirmed })
            : new FriendChange(FriendOutcome.Invalid);

    private FriendChange Confirm() => new(FriendOutcome.Confirmed,
        OwnerRecord! with { Relationship = FriendRelationship.Confirmed },
        OtherRecord! with { Relationship = FriendRelationship.Confirmed });

    private FriendChange Full() => new(FriendOutcome.Full, Other.Row(0, FriendRelationship.Confirmed));
}
