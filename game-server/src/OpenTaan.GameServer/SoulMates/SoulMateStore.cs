using OpenTaan.Protocol.Characters;

namespace OpenTaan.GameServer.SoulMates;

/// <summary>Durable relationship, invitation and bonus-setting state for each character.</summary>
public interface ISoulMateStore
{
    public const int RelationshipLimit = 2;

    ValueTask<IReadOnlyList<SoulMateRecord>> ListAsync(uint characterId, CancellationToken cancellationToken);

    ValueTask<SoulMateChange> InviteAsync(
        uint requesterId, string targetName, Func<uint, bool> isOnline, CancellationToken cancellationToken);

    ValueTask<SoulMateChange> AnswerAsync(
        uint targetId, uint requesterId, bool accept, Func<uint, bool> isOnline, CancellationToken cancellationToken);

    ValueTask<SoulMateChange> DeleteAsync(uint characterId, uint mateId, CancellationToken cancellationToken);

    ValueTask<SoulMateBonus> BonusAsync(uint characterId, byte slot, CancellationToken cancellationToken);

    ValueTask<bool> SetBonusAsync(uint characterId, byte slot, SoulMateBonus bonus, CancellationToken cancellationToken);
}

/// <summary>One mate, with their current appearance and the relationship's saved details.</summary>
public sealed record SoulMateRecord(
    uint CharacterId, string Name, ushort Level, CharacterAppear Appearance,
    DateTimeOffset StartedAt, uint TotalPoints, uint WeeklyPoints, string PreviewStageType);

public readonly record struct SoulMateBonus(bool Experience, bool Gold);

public sealed record SoulMatePeer(uint CharacterId, string Name);

public sealed record SoulMateChange(SoulMateOutcome Outcome, SoulMatePeer? Requester = null, SoulMatePeer? Target = null);

public enum SoulMateOutcome
{
    Invited,
    AlreadyInvited,
    Accepted,
    Denied,
    Deleted,
    Missing,
    Invalid,
    AlreadyMates,
    RequesterFull,
    TargetFull,
    Offline,
}

internal static class SoulMatePointWeek
{
    public static DateOnly StartingAt(DateTimeOffset date)
    {
        var utc = DateOnly.FromDateTime(date.UtcDateTime);
        return utc.AddDays(-(((int)utc.DayOfWeek + 6) % 7));
    }
}

internal sealed record SoulMatePair(
    SoulMatePeer Requester, SoulMatePeer Target, bool AreMates, int RequesterCount, int TargetCount,
    DateTimeOffset? InvitationExpiresAt)
{
    public static TimeSpan InvitationLifetime { get; } = TimeSpan.FromMinutes(2);

    public static (uint First, uint Second) Key(uint left, uint right) => (Math.Min(left, right), Math.Max(left, right));

    public SoulMateChange Invite(DateTimeOffset now, Func<uint, bool> isOnline) => Change(
        Problem() ?? (!isOnline(Target.CharacterId) ? SoulMateOutcome.Offline
            : InvitationExpiresAt > now ? SoulMateOutcome.AlreadyInvited : SoulMateOutcome.Invited));

    public SoulMateChange Answer(DateTimeOffset now, bool accept, Func<uint, bool> isOnline)
    {
        if (InvitationExpiresAt is null || InvitationExpiresAt <= now)
        {
            return Change(SoulMateOutcome.Missing);
        }

        return Change(!accept ? SoulMateOutcome.Denied
            : Problem() ?? (isOnline(Requester.CharacterId) ? SoulMateOutcome.Accepted : SoulMateOutcome.Offline));
    }

    private SoulMateChange Change(SoulMateOutcome outcome) => new(outcome, Requester, Target);

    private SoulMateOutcome? Problem() => Requester.CharacterId == Target.CharacterId ? SoulMateOutcome.Invalid
        : AreMates ? SoulMateOutcome.AlreadyMates
        : RequesterCount >= ISoulMateStore.RelationshipLimit ? SoulMateOutcome.RequesterFull
        : TargetCount >= ISoulMateStore.RelationshipLimit ? SoulMateOutcome.TargetFull
        : null;
}
