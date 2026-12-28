using OpenTaan.GameServer.Characters;

namespace OpenTaan.GameServer.Guilds;

/// <summary>Where guilds are kept. Shared by every connection.</summary>
/// <remarks>
/// Each change is checked and made in one step, so of two made at once the second is checked
/// against what the first left. Whether a character was invited, and whether it is online, is
/// the caller's to know.
/// </remarks>
public interface IGuildStore
{
    /// <summary>The guild a character is in, or null when it is in none.</summary>
    ValueTask<Guild?> FindByMemberAsync(uint characterId, CancellationToken cancellationToken);

    /// <summary>
    /// The place and points each of these guilds has now. One that is no more is left out.
    /// The points come from matches; see <see cref="ICharacterStore.KeepMatchAsync"/>.
    /// </summary>
    ValueTask<IReadOnlyDictionary<uint, GuildStanding>> StandingsAsync(IReadOnlyCollection<uint> guildIds, CancellationToken cancellationToken);

    /// <summary>
    /// Founds a guild with a character as its master, for the gold it costs: the guild is
    /// kept and the gold taken together, or neither.
    /// </summary>
    ValueTask<GuildFounding> FoundAsync(uint characterId, string name, CancellationToken cancellationToken);

    /// <summary>Makes a character a member of a guild, in the lowest grade.</summary>
    ValueTask<GuildChange> JoinAsync(uint guildId, uint characterId, CancellationToken cancellationToken);

    /// <summary>
    /// Takes a character out of its guild by its own choice, which it must then wait after to
    /// join another. The guild closes with its last member.
    /// </summary>
    ValueTask<GuildChange> LeaveAsync(uint characterId, CancellationToken cancellationToken);

    /// <summary>Takes another member out of the guild of <paramref name="actorId"/>.</summary>
    ValueTask<GuildChange> ExpelAsync(uint actorId, uint targetId, CancellationToken cancellationToken);

    /// <summary>Moves another member of the guild of <paramref name="actorId"/> one grade up or down.</summary>
    ValueTask<GuildChange> ChangeGradeAsync(uint actorId, uint targetId, bool promote, CancellationToken cancellationToken);

    /// <summary>Makes another member of its guild the master in place of <paramref name="actorId"/>, who becomes an officer.</summary>
    ValueTask<GuildChange> HandOverAsync(uint actorId, uint targetId, CancellationToken cancellationToken);

    /// <summary>Changes the notice of the guild of <paramref name="actorId"/>.</summary>
    ValueTask<GuildChange> SetNoticeAsync(uint actorId, string notice, CancellationToken cancellationToken);
}
