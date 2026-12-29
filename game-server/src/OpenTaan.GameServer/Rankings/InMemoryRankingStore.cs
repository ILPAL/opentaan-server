using OpenTaan.GameServer.Characters;

namespace OpenTaan.GameServer.Rankings;

/// <summary>The ranking of an in-memory character catalog, whose lock it shares.</summary>
public sealed class InMemoryRankingStore : IRankingStore
{
    private readonly InMemoryCharacterStore _characters;
    private readonly TimeProvider _time;
    private readonly Dictionary<uint, Standing> _standings = [];
    private DateTimeOffset? _updatedAt;

    public InMemoryRankingStore(InMemoryCharacterStore characters, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(characters);
        _characters = characters;
        _time = time ?? TimeProvider.System;
        _characters.AttachRankingStore(this);
    }

    public ValueTask<bool> UpdateAsync(DateTimeOffset due, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_characters.SyncRoot)
        {
            if (_updatedAt >= due)
            {
                return ValueTask.FromResult(false);
            }

            _updatedAt = _time.GetUtcNow();
            var place = 0;
            foreach (var info in _characters.Infos()
                .OrderByDescending(info => info.Level)
                .ThenByDescending(info => info.CurrentExperience)
                .ThenByDescending(info => info.ForceMedals)
                .ThenByDescending(info => info.KillMedals)
                .ThenByDescending(info => info.SupportMedals)
                .ThenBy(info => info.CharacterId))
            {
                int? previous = _standings.TryGetValue(info.CharacterId, out var standing) ? standing.Place : null;
                _standings[info.CharacterId] = new Standing(++place, previous, info.CurrentExperience);
            }

            return ValueTask.FromResult(true);
        }
    }

    public ValueTask<RankingPage> PageAsync(uint page, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_characters.SyncRoot)
        {
            var last = RankedCharacter.PageOf(_standings.Values.Select(standing => standing.Place).DefaultIfEmpty(1).Max());
            var shown = Math.Min(page, last);
            return ValueTask.FromResult(new RankingPage(shown, last + 1,
                [.. Ranked().Where(character => character.Page == shown).OrderBy(character => character.Place)]));
        }
    }

    public ValueTask<RankedCharacter?> FindAsync(uint characterId, CancellationToken cancellationToken) =>
        FindAsync(character => character.CharacterId == characterId, cancellationToken);

    public ValueTask<RankedCharacter?> FindByNameAsync(string name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(name);
        return FindAsync(character => CharacterNames.Comparer.Equals(character.Name, name), cancellationToken);
    }

    public ValueTask<RankedCharacter?> FindByPlaceAsync(uint place, CancellationToken cancellationToken) =>
        FindAsync(character => character.Place == place, cancellationToken);

    // The character store asks this under SyncRoot for every character it gives out.
    internal (uint Place, uint Experience) StandingOf(uint characterId) =>
        _standings.TryGetValue(characterId, out var standing) ? ((uint)standing.Place, standing.Experience) : default;

    // The character store calls this under SyncRoot as it deletes a character.
    internal void Forget(uint characterId) => _standings.Remove(characterId);

    private ValueTask<RankedCharacter?> FindAsync(Func<RankedCharacter, bool> isWanted, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_characters.SyncRoot)
        {
            return ValueTask.FromResult(Ranked().SingleOrDefault(isWanted));
        }
    }

    private IEnumerable<RankedCharacter> Ranked() => _standings.Select(entry => new RankedCharacter(
        entry.Key, _characters.FindById(entry.Key)!.Name, entry.Value.Place, entry.Value.PreviousPlace, entry.Value.Experience));

    private readonly record struct Standing(int Place, int? PreviousPlace, uint Experience);
}
