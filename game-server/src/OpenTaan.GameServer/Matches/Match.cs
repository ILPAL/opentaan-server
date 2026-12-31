using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Rooms;
using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol.GamePlay;
using OpenTaan.Protocol.Items;
using OpenTaan.Protocol.Matches;
using OpenTaan.Protocol.Rooms;

namespace OpenTaan.GameServer.Matches;

/// <summary>Where a match stands while it is played.</summary>
internal enum MatchPhase
{
    /// <summary>
    /// Every client loads the match. A mission's first turn waits for its first level to be
    /// asked for and played open; the first turn of a match between teams, for every client
    /// to report the match loaded.
    /// </summary>
    Loading,

    /// <summary>A mission's level has begun, and its first turn waits for every client to play the level's opening.</summary>
    Opening,

    /// <summary>A character has the turn: it may walk, then shoot or pass.</summary>
    Turn,

    /// <summary>The turn's character has shot, and the turn waits for every client to play the shot back.</summary>
    Shot,

    /// <summary>
    /// After a shot in a mission level whose enemies take turns, the turn has ended, and the
    /// next waits for every client to move the level's enemies; no character has the turn.
    /// </summary>
    EnemyTurn,
}

/// <summary>A room's match, a mission or a match between teams, from its start until the room waits for players again. Changed only under the room directory's lock.</summary>
/// <remarks>
/// <para>
/// The match keeps every character that started it, by slot, and which of them are out of
/// it: given up, gone with their player, or dead. Each slot's part ends one of three ways,
/// which decide what the match pays its character; see <see cref="EndingOf"/>. A player
/// out of the match still sees it
/// to its end, and its client still plays every level's opening, every shot and every turn
/// of a mission's enemies, so it is still waited for. Each character plays for the team of
/// its slot; see <see cref="Winner"/> for when that ends the match.
/// </para>
/// <para>
/// One timer at a time stands for the wait in progress: for the clients to load a match
/// between teams, or to play a mission level's opening, for the turn's character to shoot
/// or pass, for the clients to play a shot, and in a mission to move its enemies, then for
/// the players to pick their result cards. Every change of phase, and every new turn, moves <see cref="Step"/> on, and a
/// timer that fires for a step that is over finds nothing left to do.
/// </para>
/// </remarks>
internal sealed class Match : IDisposable
{
    private readonly Dictionary<byte, ClientSession> _players;
    private readonly Character?[] _characters;
    private readonly ushort[] _weapons = new ushort[GameSlotInfo.SlotCount];
    private readonly (uint ByGhost, uint ByShot)[] _boxes = new (uint, uint)[GameSlotInfo.SlotCount];
    private readonly HashSet<byte> _out = [];
    private readonly HashSet<byte> _gaveUp = [];
    private readonly HashSet<byte> _left = [];
    private readonly HashSet<byte> _dead = [];
    private readonly HashSet<ClientSession> _ready = [];
    private readonly HashSet<ClientSession> _finished = [];
    private readonly HashSet<ClientSession> _answered = [];
    private readonly IReadOnlyDictionary<byte, StartPoint> _starts;
    private readonly Dictionary<byte, (int X, int Y)> _positions = [];
    private readonly Dictionary<byte, byte> _directions = [];
    private readonly Dictionary<byte, (int X, int Y)> _ghostTargets = [];
    private readonly HashSet<byte> _bonusOwed = [];
    private readonly TurnOrder _turns = new();
    private readonly MatchStats _stats;
    private ITimer? _timer;

    private Match(
        ushort mapId,
        MissionLevels? levels,
        uint seed,
        IReadOnlyDictionary<byte, ClientSession> players,
        IReadOnlyList<Character?> characters,
        IReadOnlyList<byte> captainSlots,
        IReadOnlyDictionary<byte, StartPoint> starts,
        RewardOptions rewards,
        DateTimeOffset started)
    {
        Id = Guid.CreateVersion7(started);
        MapId = mapId;
        Levels = levels;
        Seed = seed;
        Started = started;
        _stats = new MatchStats(rewards.AssistSupportPoints, rewards.ItemGiftSupportPoints);
        _players = new Dictionary<byte, ClientSession>(players);
        _characters = [.. characters];
        _starts = starts;
        if (_characters.Length != GameSlotInfo.SlotCount || players.Keys.Any(slot => _characters[slot] is null))
        {
            throw new ArgumentException("There is a character for every slot a player plays, by slot.", nameof(characters));
        }

        CaptainSlots = captainSlots.Count == PcGameSessionStartGame.CaptainCount
            ? [.. captainSlots]
            : throw new ArgumentException($"There is one entry for each of the {PcGameSessionStartGame.CaptainCount} team numbers.", nameof(captainSlots));
    }

    /// <summary>A match of mission <paramref name="missionId"/>, started by the characters in <paramref name="players"/>.</summary>
    /// <param name="missionId">The mission played.</param>
    /// <param name="levels">The mission's levels, none of them begun.</param>
    /// <param name="seed">The value every client lays the mission out from.</param>
    /// <param name="players">The connection playing the character in each slot, by slot.</param>
    /// <param name="characters">The character in each slot as it starts the match, null for a slot with none, by slot.</param>
    /// <param name="rewards">The match's reward settings, including points for assists and item gifts.</param>
    /// <param name="started">When the match started.</param>
    public static Match OfMission(
        ushort missionId,
        MissionLevels levels,
        uint seed,
        IReadOnlyDictionary<byte, ClientSession> players,
        IReadOnlyList<Character?> characters,
        RewardOptions rewards,
        DateTimeOffset started) =>
        new(missionId, levels, seed, players, characters, PcGameSessionStartGame.NoCaptains, new Dictionary<byte, StartPoint>(), rewards, started);

    /// <summary>A match between teams, started by the characters in <paramref name="players"/>.</summary>
    /// <param name="teams">The mode, maps and team size as the match starts.</param>
    /// <param name="players">The connection playing the character in each slot, by slot, each on its slot's team.</param>
    /// <param name="characters">The character in each slot as it starts the match, null for a slot with none, by slot.</param>
    /// <param name="captainSlots">For each team number, the slot of the team's captain, or <see cref="PcGameSessionStartGame.NoCaptain"/>.</param>
    /// <param name="starts">Where the character in each slot starts, by slot: without an entry, at <see cref="MatchRules.CommonStart"/>.</param>
    /// <param name="rewards">The match's reward settings, including points for assists and item gifts.</param>
    /// <param name="started">When the match started.</param>
    public static Match BetweenTeams(
        MatchTeams teams,
        IReadOnlyDictionary<byte, ClientSession> players,
        IReadOnlyList<Character?> characters,
        IReadOnlyList<byte> captainSlots,
        IReadOnlyDictionary<byte, StartPoint> starts,
        RewardOptions rewards,
        DateTimeOffset started) =>
        new(teams.PlayedMap, levels: null, MatchRules.NoMissionSeed, players, characters, captainSlots, starts, rewards, started) { Teams = teams };

    private MatchTeams? Teams { get; init; }

    /// <summary>The match, which no other match shares, as what it paid is kept.</summary>
    public Guid Id { get; }

    /// <summary>The map the match is played on, or a mission's own number in a mission.</summary>
    public ushort MapId { get; }

    /// <summary>Which of a mission's levels runs; null in a match between teams, which has none.</summary>
    public MissionLevels? Levels { get; }

    /// <summary>Whether the match is a mission's.</summary>
    public bool IsMission => Levels is not null;

    /// <summary>The value every client lays a mission out from; <see cref="MatchRules.NoMissionSeed"/> between teams.</summary>
    public uint Seed { get; }

    /// <summary>When the match started.</summary>
    public DateTimeOffset Started { get; }

    /// <summary>
    /// For each team number, the slot of the team's captain for the whole match, or
    /// <see cref="PcGameSessionStartGame.NoCaptain"/>: none in a mission, or between teams
    /// outside the modes with captains, or for a team with no character.
    /// </summary>
    public IReadOnlyList<byte> CaptainSlots { get; }

    /// <summary>The result screen's cards, once the match is over.</summary>
    public ResultCards Cards { get; } = new();

    /// <summary>The item boxes on the field of a match between teams; a mission's are left to its clients.</summary>
    public ItemField Field { get; } = new();

    /// <summary>How many item boxes the start of the turn running let its shot drop.</summary>
    public byte ShotBoxes { get; set; }

    /// <summary>Where the match stands, until it is over.</summary>
    public MatchPhase Phase { get; private set; } = MatchPhase.Loading;

    /// <summary>Moves on with every change of phase and every new turn, so a timer can tell whether the wait it stands for is still on.</summary>
    public int Step { get; private set; }

    /// <summary>Whether the match's end has been sent: nothing about its turns follows.</summary>
    public bool IsOver { get; private set; }

    /// <summary>
    /// Whether a first turn waits for every client to report: in a mission, the first turn
    /// of a level whose opening the clients play; between teams, the match's first turn,
    /// while the clients load it.
    /// </summary>
    public bool AwaitsTurn => !IsOver && Phase == (IsMission ? MatchPhase.Opening : MatchPhase.Loading);

    /// <summary>Whether any client has reported what the first turn waits for.</summary>
    public bool AnyReady => _ready.Count > 0;

    /// <summary>The slot whose turn it is, or was last, once a turn has started.</summary>
    public byte? TurnSlot { get; private set; }

    /// <summary>The level a request made during the shot begins once every client has played the shot, if one does.</summary>
    public byte? HeldLevel { get; private set; }

    /// <summary>Whether a request made during the shot cleared the mission, which ends the match once every client has played the shot.</summary>
    public bool HeldClear { get; private set; }

    /// <summary>When the shot being played arrived.</summary>
    public DateTimeOffset ShotArrived { get; private set; }

    /// <summary>When the enemies' turn running was sent.</summary>
    public DateTimeOffset EnemyTurnSent { get; private set; }

    /// <summary>Whether the enemies of the mission level running take a turn after every shot; never in a match between teams.</summary>
    public bool WantsEnemyTurns => Levels is { WantsEnemyTurns: true };

    /// <summary>
    /// The turn count the start of each turn carries, which the client shows in a mission:
    /// how many shots the level's players have fired. A pass adds none, every level starts
    /// from 0, and a match between teams stays at 0.
    /// </summary>
    public ushort TurnCount { get; private set; }

    /// <summary>
    /// Whether the mission level running has had every turn it allows and its last shot has not
    /// begun the next level. That loses the mission once every client has played the shot back,
    /// unless it cleared the mission; see <see cref="Winner"/>. Never in a match between teams.
    /// </summary>
    public bool OutOfTurns => HeldLevel is null && Levels?.TurnLimit is { } limit && TurnCount >= limit;

    /// <summary>Whether any client has reported the shot being played finished.</summary>
    public bool AnyFinished => _finished.Count > 0;

    /// <summary>Starts waiting for every client to report the level that has just begun.</summary>
    public void LevelBegan()
    {
        Phase = MatchPhase.Opening;
        Step++;
        TurnCount = 0;
        _ready.Clear();
        _stats.NewMissionLevel();
    }

    /// <summary>Records that <paramref name="session"/>'s client reports a mission's <paramref name="level"/> ready.</summary>
    /// <param name="session">The connection reporting.</param>
    /// <param name="level">The level it reports.</param>
    /// <param name="reason">Why the report changes nothing, for the log, when it does not.</param>
    /// <returns>Whether the report counts.</returns>
    public bool Ready(ClientSession session, byte level, out string? reason)
    {
        reason = Levels is not { } levels ? "the match is no mission"
            : level != levels.Current ? $"it reports level {level} ready while level {levels.Current} runs"
            : !AwaitsTurn ? $"level {level} has had its first turn"
            : !_ready.Add(session) ? $"it reported level {level} ready already"
            : null;
        return reason is null;
    }

    /// <summary>
    /// Records that <paramref name="session"/>'s client has loaded a match between teams, and
    /// returns whether that is news: only a client's first report counts, made while the
    /// match's first turn waits for it.
    /// </summary>
    public bool Loaded(ClientSession session) => !IsMission && AwaitsTurn && _ready.Add(session);

    /// <summary>Whether a first turn waits and every one of <paramref name="members"/> has reported what it waits for.</summary>
    public bool EveryoneReady(IEnumerable<ClientSession> members) => AwaitsTurn && members.All(_ready.Contains);

    /// <summary>The members of <paramref name="members"/> that have not reported what the first turn waits for.</summary>
    public IReadOnlyList<ClientSession> NotReady(IEnumerable<ClientSession> members) => [.. members.Where(member => !_ready.Contains(member))];

    /// <summary>
    /// Starts the first turn of the match, or of a mission's level, and returns its slot: the
    /// slot the turn was handed to, if its character is still in the match, otherwise the
    /// lowest one in it.
    /// </summary>
    /// <exception cref="InvalidOperationException">Every character is out of the match.</exception>
    public byte StartTurn()
    {
        var inPlay = InPlayOrdered();
        if (inPlay.Length == 0)
        {
            throw new InvalidOperationException("A turn starts only while a character is in the match.");
        }

        HandTurnTo(TurnSlot is { } current && inPlay.Contains(current) ? current : inPlay[0]);
        return TurnSlot!.Value;
    }

    /// <summary>
    /// Starts the turn of the character in <paramref name="slot"/>. A bonus still owed to it
    /// for a shot of its last turn is owed no more: its client asks for one only as that turn
    /// ends.
    /// </summary>
    public void HandTurnTo(byte slot)
    {
        TurnSlot = slot;
        Phase = MatchPhase.Turn;
        Step++;
        _turns.Played(slot);
        _bonusOwed.Remove(slot);
        _stats.NewTurn();
    }

    /// <summary>Owes the character in <paramref name="slot"/> the bonus its client asks for as the turn in which it shot ends.</summary>
    public void OweBonus(byte slot) => _bonusOwed.Add(slot);

    /// <summary>Settles the bonus owed to the character in <paramref name="slot"/>, and returns whether one was.</summary>
    public bool TakeBonus(byte slot) => _bonusOwed.Remove(slot);

    /// <summary>Hands the next turn to the character in <paramref name="slot"/>, to start once the level about to begin has been played open.</summary>
    public void HandNextTurnTo(byte slot) => TurnSlot = slot;

    /// <summary>
    /// The slot of the character still in the match whose turn comes after the turn of the
    /// one in <paramref name="slot"/>, as <see cref="TurnOrder"/> has it: the teams take turns,
    /// each through its characters, the least delayed first, and <paramref name="slot"/> plays
    /// again only when no other can. Null when every character is out.
    /// </summary>
    public byte? NextInPlay(byte slot) => _turns.After(slot, InPlayOrdered());

    /// <summary>
    /// Records how long the turn the character in <paramref name="slot"/> has just had took,
    /// which decides when its team's next round comes to it. A mission's players go in slot
    /// order whatever their turns take.
    /// </summary>
    public void TurnTook(byte slot, uint delay)
    {
        if (!IsMission)
        {
            _turns.Delayed(slot, delay);
        }
    }

    /// <summary>Whether the character in <paramref name="slot"/> started the match and is still in it.</summary>
    public bool InPlay(byte slot) => _players.ContainsKey(slot) && !_out.Contains(slot);

    /// <summary>Whether <paramref name="session"/> plays the character in <paramref name="slot"/>.</summary>
    public bool IsPlayedBy(byte slot, ClientSession session) => _players.TryGetValue(slot, out var player) && player == session;

    /// <summary>Whether it is the turn of the character in <paramref name="slot"/>, which <paramref name="session"/> plays and which is still in the match.</summary>
    public bool HasTurn(byte slot, ClientSession session) =>
        Phase == MatchPhase.Turn && TurnSlot == slot && IsPlayedBy(slot, session) && InPlay(slot);

    /// <summary>Records the accepted shot and starts waiting for every client to play it back.</summary>
    /// <param name="shot">The shot the turn's character fired.</param>
    /// <param name="now">When the shot arrived.</param>
    public void BeginShot(PcGamePlayScenario shot, DateTimeOffset now)
    {
        _stats.RecordShot(this, shot);
        TurnTook(shot.FiringSlot, shot.Delay);
        Phase = MatchPhase.Shot;
        Step++;
        if (IsMission)
        {
            TurnCount = (ushort)Math.Min(TurnCount + 1, ushort.MaxValue);
        }

        ShotArrived = now;
        HeldLevel = null;
        HeldClear = false;
        _finished.Clear();
    }

    /// <summary>
    /// Records that <paramref name="session"/>'s client has played the shot back, and returns
    /// whether that is news: each client reports a shot twice, and the second report, which
    /// may come once the shot is over, changes nothing.
    /// </summary>
    public bool Finished(ClientSession session) => _finished.Add(session);

    /// <summary>Whether <paramref name="session"/>'s client has reported the last shot played back.</summary>
    public bool HasFinished(ClientSession session) => _finished.Contains(session);

    /// <summary>Whether a shot is being played and every one of <paramref name="members"/> has reported it played back.</summary>
    public bool EveryoneFinished(IEnumerable<ClientSession> members) => !IsOver && Phase == MatchPhase.Shot && members.All(_finished.Contains);

    /// <summary>The members of <paramref name="members"/> that have not reported the shot being played back.</summary>
    public IReadOnlyList<ClientSession> NotFinished(IEnumerable<ClientSession> members) => [.. members.Where(member => !_finished.Contains(member))];

    /// <summary>
    /// Starts waiting for every client to move the level's enemies, after the turn's shot,
    /// and returns the counter that tells them which turn of the enemies it is: the level's
    /// turn count, which a shot has raised above 0, since a counter of 0 would place the
    /// level's first enemies again.
    /// </summary>
    /// <param name="now">When the enemies' turn is sent.</param>
    /// <exception cref="InvalidOperationException">No shot has been fired in the level.</exception>
    public uint BeginEnemyTurn(DateTimeOffset now)
    {
        if (TurnCount == 0)
        {
            throw new InvalidOperationException("The enemies take a turn only after a shot of the level.");
        }

        Phase = MatchPhase.EnemyTurn;
        Step++;
        EnemyTurnSent = now;
        _answered.Clear();
        return TurnCount;
    }

    /// <summary>Records that <paramref name="session"/>'s client reports the enemies' turn over on its screen.</summary>
    /// <param name="session">The connection reporting, which reports once however many characters it plays.</param>
    /// <param name="counter">The counter its report carries.</param>
    /// <param name="reason">Why the report changes nothing, for the log, when it does not.</param>
    /// <returns>Whether the report counts.</returns>
    public bool Answered(ClientSession session, uint counter, out string? reason)
    {
        reason = IsOver || Phase != MatchPhase.EnemyTurn ? "the enemies are taking no turn"
            : counter != TurnCount ? $"it reports the enemies' turn {counter} over while turn {TurnCount} is theirs"
            : !_answered.Add(session) ? $"it reported the enemies' turn {counter} over already"
            : null;
        return reason is null;
    }

    /// <summary>Whether any client has reported the enemies' turn running over.</summary>
    public bool AnyAnswered => _answered.Count > 0;

    /// <summary>Whether the enemies are taking their turn and every one of <paramref name="members"/> has reported it over.</summary>
    public bool EveryoneAnswered(IEnumerable<ClientSession> members) => !IsOver && Phase == MatchPhase.EnemyTurn && members.All(_answered.Contains);

    /// <summary>The members of <paramref name="members"/> that have not reported the enemies' turn over.</summary>
    public IReadOnlyList<ClientSession> NotAnswered(IEnumerable<ClientSession> members) => [.. members.Where(member => !_answered.Contains(member))];

    /// <summary>Holds the mission level that has just begun, which is announced once every client has played the shot.</summary>
    public void HoldLevel() => HeldLevel = Levels?.Current;

    /// <summary>Holds the mission's clear, which ends the match once every client has played the shot.</summary>
    public void HoldClear() => HeldClear = true;

    /// <summary>Takes the character in <paramref name="slot"/> out of the match as dead, and returns whether it was not dead already.</summary>
    public bool Died(byte slot, bool reportedFromShot)
    {
        if (!_dead.Add(slot))
        {
            return false;
        }

        _stats.RecordPlayerDeath(this, slot, reportedFromShot);
        _out.Add(slot);
        return true;
    }

    /// <summary>Whether the character in <paramref name="slot"/> has died in the match.</summary>
    public bool IsDead(byte slot) => _dead.Contains(slot);

    /// <summary>Records support for an item gifted during the teammate's turn.</summary>
    public void RecordItemUse(PcGamePlayUseItem use) => _stats.RecordGift(this, use);

    /// <summary>The statistics of the character in <paramref name="slot"/>.</summary>
    public MatchStatistics StatsOf(byte slot) => _stats.Of(slot);

    /// <summary>Keeps the weapons sent at the start, after any random picks were drawn.</summary>
    public void KeepWeapons(IReadOnlyList<GameSlotPlayInfo> players)
    {
        foreach (var player in players)
        {
            _weapons[player.SlotIndex] = player.WeaponId;
        }
    }

    /// <summary>Takes a box off the field and counts it for the character that caught it.</summary>
    public bool CatchBox(byte slot, ulong id, bool byGhost)
    {
        if (!Field.Caught(id))
        {
            return false;
        }

        if (byGhost)
        {
            _boxes[slot].ByGhost++;
        }
        else
        {
            _boxes[slot].ByShot++;
        }

        return true;
    }

    /// <summary>What counts for the quests of a character that played to the end.</summary>
    public QuestDeeds DeedsOf(byte slot, byte kills, bool withFriend) =>
        new(Teams, _weapons[slot], kills, _boxes[slot].ByGhost, _boxes[slot].ByShot, withFriend);

    /// <summary>Where the character in <paramref name="slot"/> starts the match.</summary>
    public StartPoint StartOf(byte slot) => _starts.GetValueOrDefault(slot, MatchRules.CommonStart);

    /// <summary>Records where the character in <paramref name="slot"/> stands now.</summary>
    public void Moved(byte slot, int x, int y) => _positions[slot] = (x, y);

    /// <summary>Where the character in <paramref name="slot"/> was last reported standing, or where it started before any report.</summary>
    public (int X, int Y) PositionOf(byte slot) =>
        _positions.TryGetValue(slot, out var position) ? position : (StartOf(slot).X, StartOf(slot).Y);

    /// <summary>Records which way the character in <paramref name="slot"/> faces now.</summary>
    public void Turned(byte slot, byte direction) => _directions[slot] = direction;

    /// <summary>
    /// Which way the character in <paramref name="slot"/> was last reported facing, or faced
    /// at the start before any report: 0 is right, anything else left.
    /// </summary>
    public byte DirectionOf(byte slot) =>
        _directions.TryGetValue(slot, out var direction) ? direction : (byte)(StartOf(slot).FacesLeft ? 1 : 0);

    /// <summary>Where each character still in the match stands, as <see cref="PositionOf"/> has it, in slot order.</summary>
    public IReadOnlyList<(int X, int Y)> InPlayPositions() => [.. InPlayOrdered().Select(PositionOf)];

    /// <summary>Records where the ghost of the character in <paramref name="slot"/> is to go.</summary>
    public void AimGhost(byte slot, int x, int y) => _ghostTargets[slot] = (x, y);

    /// <summary>Records where the ghost of the character in <paramref name="slot"/> stopped, and forgets its target once it is there.</summary>
    public void GhostStopped(byte slot, int x, int y)
    {
        Moved(slot, x, y);
        if (_ghostTargets.TryGetValue(slot, out var target) && target == (x, y))
        {
            _ghostTargets.Remove(slot);
        }
    }

    /// <summary>
    /// The move of every ghost that has not reached its target yet, in slot order: from where
    /// it stands, as <see cref="PositionOf"/> has it, to its target. A ghost that stops short is
    /// sent on its way again with every turn, until it arrives.
    /// </summary>
    public IReadOnlyList<GhostMove> GhostMoves() =>
    [
        .. _ghostTargets
            .OrderBy(ghost => ghost.Key)
            .Select(ghost => (Slot: ghost.Key, From: PositionOf(ghost.Key), To: ghost.Value))
            .Where(ghost => ghost.From != ghost.To)
            .Select(ghost => new GhostMove(ghost.Slot, ghost.From.X, ghost.From.Y, ghost.To.X, ghost.To.Y)),
    ];

    /// <summary>
    /// The team that has won the match, or null while it goes on: in a mission, the players'
    /// team once the mission is cleared, even by a shot that also killed its last player, and
    /// the mission's own once a level is <see cref="OutOfTurns"/>;
    /// otherwise the other team once one team has nobody left in play. A team that never had
    /// a character in the match, as a mission's own side, is never out. When one shot takes
    /// the last of both teams out, the team whose character fired it wins.
    /// </summary>
    public byte? Winner()
    {
        if (HeldClear)
        {
            return MatchRules.PlayersTeam;
        }

        if (OutOfTurns)
        {
            return MatchRules.MissionsTeam;
        }

        var firstOut = IsTeamOut(1);
        var secondOut = IsTeamOut(2);
        return firstOut && secondOut ? Seating.TeamOf(TurnSlot ?? 0)
            : firstOut ? (byte)2
            : secondOut ? (byte)1
            : null;
    }

    /// <summary>
    /// Takes every character <paramref name="session"/> plays out of the match, and returns
    /// whether any was still in it. Those still in it gave up; a ghost among them did not.
    /// </summary>
    public bool GiveUp(ClientSession session)
    {
        var giving = SlotsOf(session).Where(slot => !_out.Contains(slot)).ToArray();
        _gaveUp.UnionWith(giving);
        _out.UnionWith(giving);
        return giving.Length > 0;
    }

    /// <summary>
    /// Takes every character <paramref name="session"/> plays out of the match, and stops
    /// waiting for its client. Their ghosts leave the field with them, so none is moved again.
    /// </summary>
    public void Leave(ClientSession session)
    {
        foreach (var slot in SlotsOf(session))
        {
            _out.Add(slot);
            _left.Add(slot);
            _ghostTargets.Remove(slot);
        }

        _ready.Remove(session);
        _finished.Remove(session);
        _answered.Remove(session);
    }

    /// <summary>The slots of the characters that started the match, each with its character's id and player, in slot order.</summary>
    public IEnumerable<(byte Slot, uint CharacterId, ClientSession Player)> Characters() =>
        _players.Keys.Order().Select(slot => (slot, _characters[slot]!.CharacterId, _players[slot]));

    /// <summary>
    /// The abilities of every item the character in <paramref name="slot"/> wore as the match
    /// started, which its client plays the whole match with; none for a slot no character
    /// started in. What the items gave as a set is not among them: the server pays nothing for it.
    /// </summary>
    public OptionList WornOptions(byte slot) => _characters[slot]?.WornOptions ?? OptionList.Empty;

    /// <summary>
    /// Whether the character in <paramref name="slot"/> has <see cref="AbilityTypes.Necklace"/>. An
    /// expired necklace counts while it is worn: the client goes by the same abilities, which its room was sent.
    /// </summary>
    public bool WearsNecklace(byte slot) => WornOptions(slot).Options.Any(option => option.Type == AbilityTypes.Necklace);

    /// <summary>As <see cref="WornOptions"/>, without those of an item that had expired by then, which pays nothing more.</summary>
    public OptionList UnexpiredOptions(byte slot) => _characters[slot]?.Worn.OptionsAt(Started) ?? OptionList.Empty;

    /// <summary>Whether the character in <paramref name="slot"/> is its team's captain.</summary>
    public bool IsCaptain(byte slot) => CaptainSlots[Seating.TeamOf(slot)] == slot;

    /// <summary>
    /// How the part of the character in <paramref name="slot"/> ended, so far: its player
    /// left the room while the match went on, or gave up while the character was in play, or
    /// neither, and saw it to the end, the character alive or a ghost.
    /// </summary>
    public MatchEnding EndingOf(byte slot) =>
        _left.Contains(slot) ? MatchEnding.Left
        : _gaveUp.Contains(slot) ? MatchEnding.GaveUp
        : MatchEnding.Played;

    /// <summary>Marks the match over, and stops any wait in progress.</summary>
    public void End()
    {
        IsOver = true;
        Step++;
        Disarm();
    }

    /// <summary>Makes <paramref name="timer"/> the wait in progress, ending any other.</summary>
    public void Arm(ITimer timer)
    {
        Disarm();
        _timer = timer;
    }

    /// <summary>Ends the wait in progress, if any.</summary>
    public void Disarm()
    {
        _timer?.Dispose();
        _timer = null;
    }

    /// <summary>Ends the wait in progress, if any: the match is of no further use.</summary>
    public void Dispose() => Disarm();

    private byte[] InPlayOrdered() => [.. _players.Keys.Where(slot => !_out.Contains(slot)).Order()];

    // Whether the team had characters in the match and every one of them is out.
    private bool IsTeamOut(byte team)
    {
        var members = _players.Keys.Where(slot => Seating.TeamOf(slot) == team).ToArray();
        return members.Length > 0 && members.All(_out.Contains);
    }

    private IEnumerable<byte> SlotsOf(ClientSession session) =>
        _players.Where(player => player.Value == session).Select(player => player.Key).ToArray();
}
