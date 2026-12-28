using OpenTaan.GameServer.Guilds;

namespace OpenTaan.Tests.GameServer;

/// <summary>A guild store whose next change fails when a test says so, as with its database down.</summary>
internal sealed class FailingGuildStore(IGuildStore store) : IGuildStore
{
    public bool FailNext { get; set; }

    /// <summary>Whether reading how guilds stand fails, every time.</summary>
    public bool FailStandings { get; set; }

    public ValueTask<Guild?> FindByMemberAsync(uint characterId, CancellationToken cancellationToken) =>
        store.FindByMemberAsync(characterId, cancellationToken);

    public ValueTask<IReadOnlyDictionary<uint, GuildStanding>> StandingsAsync(
        IReadOnlyCollection<uint> guildIds, CancellationToken cancellationToken) =>
        FailStandings
            ? ValueTask.FromException<IReadOnlyDictionary<uint, GuildStanding>>(new IOException("The guilds cannot be reached."))
            : store.StandingsAsync(guildIds, cancellationToken);

    public ValueTask<GuildFounding> FoundAsync(uint characterId, string name, CancellationToken cancellationToken) =>
        UnlessFailing(() => store.FoundAsync(characterId, name, cancellationToken));

    public ValueTask<GuildChange> JoinAsync(uint guildId, uint characterId, CancellationToken cancellationToken) =>
        UnlessFailing(() => store.JoinAsync(guildId, characterId, cancellationToken));

    public ValueTask<GuildChange> LeaveAsync(uint characterId, CancellationToken cancellationToken) =>
        UnlessFailing(() => store.LeaveAsync(characterId, cancellationToken));

    public ValueTask<GuildChange> ExpelAsync(uint actorId, uint targetId, CancellationToken cancellationToken) =>
        UnlessFailing(() => store.ExpelAsync(actorId, targetId, cancellationToken));

    public ValueTask<GuildChange> ChangeGradeAsync(uint actorId, uint targetId, bool promote, CancellationToken cancellationToken) =>
        UnlessFailing(() => store.ChangeGradeAsync(actorId, targetId, promote, cancellationToken));

    public ValueTask<GuildChange> HandOverAsync(uint actorId, uint targetId, CancellationToken cancellationToken) =>
        UnlessFailing(() => store.HandOverAsync(actorId, targetId, cancellationToken));

    public ValueTask<GuildChange> SetNoticeAsync(uint actorId, string notice, CancellationToken cancellationToken) =>
        UnlessFailing(() => store.SetNoticeAsync(actorId, notice, cancellationToken));

    private ValueTask<T> UnlessFailing<T>(Func<ValueTask<T>> change)
    {
        var fails = FailNext;
        FailNext = false;
        return fails ? ValueTask.FromException<T>(new IOException("The guilds cannot be reached.")) : change();
    }
}
