using Microsoft.Extensions.Options;
using OpenTaan.GameServer.Characters;

namespace OpenTaan.GameServer.Guilds;

/// <summary>Guilds held with an in-memory character catalog, whose lock they share.</summary>
public sealed class InMemoryGuildStore : IGuildStore
{
    private readonly InMemoryCharacterStore _characters;
    private readonly GuildOptions _options;
    private readonly TimeProvider _time;

    // Each guild as it was last changed. Its place, and its members' names and levels, are
    // worked out again as it is given out.
    private readonly Dictionary<uint, Guild> _guilds = [];
    private readonly Dictionary<uint, uint> _guildOf = [];
    private readonly Dictionary<uint, DateTimeOffset> _leftAt = [];
    private uint _nextId = 1;

    public InMemoryGuildStore(InMemoryCharacterStore characters, IOptions<GuildOptions> options, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(characters);
        ArgumentNullException.ThrowIfNull(options);
        _characters = characters;
        _options = options.Value;
        _time = time ?? TimeProvider.System;
        _characters.AttachGuildStore(this);
    }

    public ValueTask<Guild?> FindByMemberAsync(uint characterId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_characters.SyncRoot)
        {
            return ValueTask.FromResult(GuildOf(characterId) is { } guild ? Current(guild) : null);
        }
    }

    public ValueTask<GuildFounding> FoundAsync(uint characterId, string name, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!GuildNames.IsValid(name))
        {
            return ValueTask.FromResult(new GuildFounding(GuildOutcome.InvalidName));
        }

        lock (_characters.SyncRoot)
        {
            if (_characters.FindById(characterId) is not { } founder)
            {
                return ValueTask.FromResult(new GuildFounding(GuildOutcome.NoSuchCharacter));
            }

            var problem = GuildEntry.FoundingProblem(_options, HasMember(characterId), founder.Info.Level, founder.Info.Gold)
                ?? (_guilds.Values.Any(guild => CharacterNames.Comparer.Equals(guild.Name, name)) ? GuildOutcome.NameTaken : null);
            if (problem is { } outcome)
            {
                return ValueTask.FromResult(new GuildFounding(outcome));
            }

            var founded = new Guild(_nextId++, name, string.Empty, Points: 0, Place: 0,
                [new GuildMemberRecord(characterId, founder.Name, founder.Info.Level, GuildGrade.Master, _time.GetUtcNow())]);
            Keep(founded);
            var goldLeft = _characters.SpendGold(characterId, _options.FoundingCost);
            return ValueTask.FromResult(new GuildFounding(GuildOutcome.Done, Current(founded), goldLeft));
        }
    }

    public ValueTask<GuildChange> JoinAsync(uint guildId, uint characterId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_characters.SyncRoot)
        {
            if (_characters.FindById(characterId) is not { } joining)
            {
                return ValueTask.FromResult(new GuildChange(GuildOutcome.NoSuchCharacter));
            }

            if (!_guilds.TryGetValue(guildId, out var guild))
            {
                return ValueTask.FromResult(new GuildChange(GuildOutcome.NoSuchGuild));
            }

            var now = _time.GetUtcNow();
            DateTimeOffset? leftAt = _leftAt.TryGetValue(characterId, out var left) ? left : null;
            if (GuildEntry.JoiningProblem(_options, HasMember(characterId), leftAt, now, guild.Members.Count) is { } problem)
            {
                return ValueTask.FromResult(new GuildChange(problem));
            }

            var joined = guild with
            {
                Members = [.. guild.Members, new GuildMemberRecord(characterId, joining.Name, joining.Info.Level, GuildGrade.Member, now)],
            };
            Keep(joined);
            return ValueTask.FromResult(GuildChange.Done(Current(joined)));
        }
    }

    public ValueTask<GuildChange> LeaveAsync(uint characterId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_characters.SyncRoot)
        {
            var change = Change(characterId, guild => guild.Leave(characterId));
            if (change.Outcome is GuildOutcome.Done or GuildOutcome.Closed)
            {
                _leftAt[characterId] = _time.GetUtcNow();
            }

            return ValueTask.FromResult(change);
        }
    }

    public ValueTask<GuildChange> ExpelAsync(uint actorId, uint targetId, CancellationToken cancellationToken) =>
        ChangeAsync(actorId, guild => guild.Expel(actorId, targetId), cancellationToken);

    public ValueTask<GuildChange> ChangeGradeAsync(uint actorId, uint targetId, bool promote, CancellationToken cancellationToken) =>
        ChangeAsync(actorId, guild => guild.ChangeGrade(actorId, targetId, promote), cancellationToken);

    public ValueTask<GuildChange> HandOverAsync(uint actorId, uint targetId, CancellationToken cancellationToken) =>
        ChangeAsync(actorId, guild => guild.HandOver(actorId, targetId), cancellationToken);

    public ValueTask<GuildChange> SetNoticeAsync(uint actorId, string notice, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notice);
        return ChangeAsync(actorId, guild => guild.SetNotice(actorId, notice), cancellationToken);
    }

    public ValueTask<IReadOnlyDictionary<uint, GuildStanding>> StandingsAsync(IReadOnlyCollection<uint> guildIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(guildIds);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_characters.SyncRoot)
        {
            return ValueTask.FromResult<IReadOnlyDictionary<uint, GuildStanding>>(guildIds.Where(_guilds.ContainsKey)
                .ToDictionary(guildId => guildId, guildId => new GuildStanding(PlaceOf(_guilds[guildId]), _guilds[guildId].Points)));
        }
    }

    // The character store calls this under SyncRoot as it keeps a match, for a member of a guild.
    internal void AddPoints(uint characterId, uint points)
    {
        var guild = _guilds[_guildOf[characterId]];
        _guilds[guild.GuildId] = guild with { Points = (uint)Math.Min((ulong)guild.Points + points, uint.MaxValue) };
    }

    // The character store asks this under SyncRoot before it deletes a character.
    internal bool HasMember(uint characterId) => _guildOf.ContainsKey(characterId);

    // The character store asks this under SyncRoot for every character it gives out.
    internal string NameOf(uint characterId) => GuildOf(characterId)?.Name ?? string.Empty;

    private ValueTask<GuildChange> ChangeAsync(uint actorId, Func<Guild, GuildChange> change, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_characters.SyncRoot)
        {
            return ValueTask.FromResult(Change(actorId, change));
        }
    }

    private GuildChange Change(uint actorId, Func<Guild, GuildChange> change)
    {
        if (GuildOf(actorId) is not { } guild)
        {
            return new GuildChange(GuildOutcome.NotInGuild);
        }

        var result = change(Current(guild));
        if (result.Outcome == GuildOutcome.Closed || result.Guild is not null)
        {
            Forget(guild);
        }

        if (result.Guild is { } changed)
        {
            Keep(changed);
        }

        return result;
    }

    private Guild? GuildOf(uint characterId) => _guildOf.TryGetValue(characterId, out var guildId) ? _guilds[guildId] : null;

    // Ids grow, so of two guilds the one with the lower is the older.
    private uint PlaceOf(Guild guild) => 1 + (uint)_guilds.Values.Count(other =>
        other.Points > guild.Points || (other.Points == guild.Points && other.GuildId < guild.GuildId));

    private Guild Current(Guild guild) => guild with
    {
        Place = PlaceOf(guild),
        Members = [.. guild.Members.Select(member => _characters.FindById(member.CharacterId) is { } character
            ? member with { Name = character.Name, Level = character.Info.Level }
            : member)],
    };

    private void Keep(Guild guild)
    {
        _guilds[guild.GuildId] = guild;
        foreach (var member in guild.Members)
        {
            _guildOf[member.CharacterId] = guild.GuildId;
        }
    }

    private void Forget(Guild guild)
    {
        _guilds.Remove(guild.GuildId);
        foreach (var member in guild.Members)
        {
            _guildOf.Remove(member.CharacterId);
        }
    }
}
