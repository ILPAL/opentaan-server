using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Inventories;
using OpenTaan.GameServer.Matches;
using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol.Items;
using OpenTaan.Protocol.Lobby;
using OpenTaan.Protocol.Matches;
using OpenTaan.Protocol.Rooms;

namespace OpenTaan.GameServer.Rooms;

/// <summary>A room: its rules, its slots, who hosts it, and the match it plays. Changed only under <see cref="RoomDirectory"/>'s lock.</summary>
/// <remarks>
/// <para>
/// A room has <see cref="GameSlotInfo.SlotCount"/> slots, on two teams as
/// <see cref="Seating"/> describes. In a mission room the second team's slots are closed
/// for good: that side is the mission's own enemies, which every client plays from its own
/// copy of the mission.
/// </para>
/// <para>
/// What the room holds and what its members and the lobby are sent come from the same
/// place, here, so the two cannot drift apart.
/// </para>
/// </remarks>
internal sealed class Room
{
    /// <summary>The mission a new mission room plays until its host picks another, as the reference sessions have it.</summary>
    public const ushort FirstMission = 0;

    // The map a new room of teams has, as the reference sessions have it. The create
    // dialog sends 0 for both kinds of room.
    private const ushort FirstMap = 1;

    private readonly TakenSlot?[] _seats = new TakenSlot?[GameSlotInfo.SlotCount];
    private readonly bool[] _closed = new bool[GameSlotInfo.SlotCount];
    private readonly SetBonuses _setBonuses;

    // The characters volunteering as captain while the room chooses its captains.
    private readonly HashSet<uint> _volunteers = [];

    /// <summary>
    /// A room numbered <paramref name="number"/> in <paramref name="host"/>'s channel, with
    /// the rules <paramref name="requested"/> asks for, and nobody in it yet.
    /// </summary>
    /// <remarks>
    /// Only the rules are taken from the request. The status, the player counts and the
    /// map are the server's, and so is the grade, which its host's necklace decides.
    /// </remarks>
    /// <param name="number">The room's number.</param>
    /// <param name="requested">The rules asked for.</param>
    /// <param name="host">Who asked for the room.</param>
    /// <param name="setBonuses">What the characters in the room have for wearing sets of clothes.</param>
    public Room(ushort number, GameSessionInfo requested, RoomMember host, SetBonuses setBonuses)
    {
        _setBonuses = setBonuses;
        Number = number;
        ChannelId = host.ChannelId;
        Name = requested.Name;
        Password = requested.Password;
        GameType = requested.GameType;
        GameMode = requested.GameMode;
        ChanceMode = requested.ChanceMode;
        MapId = IsMission ? FirstMission : FirstMap;
        Host = host;

        for (var slot = 0; slot < _closed.Length; slot++)
        {
            _closed[slot] = IsMission && Seating.TeamOf(slot) == 2;
        }
    }

    /// <summary>The room's number, by which every packet names it.</summary>
    public ushort Number { get; }

    /// <summary>The channel whose lobby lists the room.</summary>
    public ushort ChannelId { get; }

    /// <summary>The room's name.</summary>
    public string Name { get; }

    /// <summary>The password a player must give to enter, or null.</summary>
    public string? Password { get; }

    /// <summary>The kind of match the room plays.</summary>
    public GameType GameType { get; }

    /// <summary>The rules its match is played by.</summary>
    public GameMode GameMode { get; private set; }

    /// <summary>The chances its match gives.</summary>
    public ChanceMode ChanceMode { get; private set; }

    /// <summary>
    /// The map its match is played on, or a mission's own number in a mission room. A
    /// random pick is kept as it is, so the room shows it; the match decides the map.
    /// </summary>
    public ushort MapId { get; private set; }

    /// <summary>A mission's difficulty: 0, the easiest, until the host changes it. Always 0 outside a mission room.</summary>
    public byte Difficulty { get; private set; }

    /// <summary>Where the room stands: waiting for players, or playing a match, its result screen included.</summary>
    public RoomStatus Status { get; private set; } = RoomStatus.Waiting;

    /// <summary>
    /// Whether it is a Super room, as its host's necklace made it when <see cref="Regrade"/>
    /// last looked.
    /// </summary>
    public bool IsSuper { get; private set; }

    /// <summary>The room's grade, as the client is told it.</summary>
    public byte Grade => IsSuper ? GameSessionInfo.SuperGrade : (byte)0;

    /// <summary>The match the room plays, from its start until the room waits again, or null.</summary>
    public Match? Match { get; private set; }

    /// <summary>The connection hosting the room.</summary>
    public RoomMember Host { get; private set; }

    /// <summary>Whether the room plays missions.</summary>
    public bool IsMission => GameType == GameType.Mission;

    /// <summary>
    /// Whether the room is choosing its captains: from its host's asking until its match
    /// starts, or its game mode changes.
    /// </summary>
    public bool IsChoosingCaptains { get; private set; }

    /// <summary>Whether no slot holds a character.</summary>
    public bool IsEmpty => SeatedCount == 0;

    /// <summary>How many characters the room holds.</summary>
    public int SeatedCount => _seats.Count(seat => seat is not null);

    /// <summary>How many slots are not closed, taken or not: as many characters as the room can hold now.</summary>
    public int OpenCount => _closed.Count(closed => !closed);

    /// <summary>The connections in the room, each once, in the order of the first slot each holds.</summary>
    public IReadOnlyList<RoomMember> Members() =>
        [.. _seats.OfType<TakenSlot>().Select(seat => seat.Member).DistinctBy(member => member.Session)];

    /// <summary>The connections with characters on team <paramref name="team"/>, each once, in the order of the first slot each holds there.</summary>
    public IReadOnlyList<RoomMember> MembersOn(byte team) =>
    [
        .. Enumerable.Range(0, _seats.Length)
            .Where(slot => Seating.TeamOf(slot) == team)
            .Select(slot => _seats[slot]?.Member)
            .OfType<RoomMember>()
            .DistinctBy(member => member.Session),
    ];

    /// <summary>What each slot holds, by index.</summary>
    public IReadOnlyList<SlotUse> Uses() => [.. Enumerable.Range(0, _seats.Length).Select(UseOf)];

    /// <summary>Whether <paramref name="session"/> hosts the room.</summary>
    public bool IsHost(ClientSession session) => Host.Session == session;

    /// <summary>The connection <paramref name="session"/> as the room holds it, or null when it is not in the room.</summary>
    public RoomMember? MemberOf(ClientSession session) =>
        _seats.OfType<TakenSlot>().FirstOrDefault(seat => seat.Member.Session == session)?.Member;

    /// <summary>The slots <paramref name="session"/> holds, in rising order: none when it is not in the room.</summary>
    public IReadOnlyList<byte> SlotsOf(ClientSession session) =>
        [.. Enumerable.Range(0, _seats.Length).Where(slot => _seats[slot]?.Member.Session == session).Select(slot => (byte)slot)];

    /// <summary>The open slots of team <paramref name="team"/>, in rising order.</summary>
    public IReadOnlyList<byte> OpenSlotsOn(byte team) =>
        [.. Enumerable.Range(0, _seats.Length).Where(slot => Seating.TeamOf(slot) == team && UseOf(slot) == SlotUse.Open).Select(slot => (byte)slot)];

    /// <summary>The slot holding character <paramref name="characterId"/>, or null when no slot does.</summary>
    public byte? SlotOf(uint characterId) =>
        Array.FindIndex(_seats, seat => seat?.Character.CharacterId == characterId) is var slot and >= 0 ? (byte)slot : null;

    /// <summary>The connection whose character is in slot <paramref name="slot"/>, which must hold one.</summary>
    public RoomMember MemberIn(byte slot) =>
        _seats[slot]?.Member ?? throw new InvalidOperationException($"Slot {slot} holds no character.");

    /// <summary>Whether every character in the room is ready to start, its host's apart: the host starts the match instead.</summary>
    public bool GuestsReady => _seats.OfType<TakenSlot>().All(seat => seat.Member.Session == Host.Session || seat.IsReady);

    /// <summary>The connection playing the character in each slot, by slot: the slots holding characters only.</summary>
    public IReadOnlyDictionary<byte, ClientSession> PlayersBySlot() => Enumerable.Range(0, _seats.Length)
        .Where(slot => _seats[slot] is not null)
        .ToDictionary(slot => (byte)slot, slot => _seats[slot]!.Member.Session);

    /// <summary>How each character in the room starts a match, in the order of their slots.</summary>
    /// <param name="options">The match settings.</param>
    /// <param name="startOf">Where the character in a slot starts.</param>
    /// <param name="weaponPlayed">The weapon a character plays with, from the one it picked: asked once for each character.</param>
    public IReadOnlyList<GameSlotPlayInfo> PlayData(MatchOptions options, Func<byte, StartPoint> startOf, Func<ushort, ushort> weaponPlayed) =>
    [
        .. Enumerable.Range(0, _seats.Length)
            .Where(slot => _seats[slot] is not null)
            .Select(slot => MatchRules.StartOf((byte)slot, startOf((byte)slot), weaponPlayed(_seats[slot]!.WeaponId), AbilitiesOf(_seats[slot]!), options)),
    ];

    /// <summary>The level of the character in each slot, null for a slot with none, by slot.</summary>
    public IReadOnlyList<ushort?> Levels() => [.. _seats.Select(seat => seat?.Character.Info.Level)];

    /// <summary>The character in each slot as it is now, null for a slot with none, by slot.</summary>
    public IReadOnlyList<Character?> Characters() => [.. _seats.Select(seat => seat?.Character)];

    /// <summary>The id of the character in each slot, null for a slot with none, by slot.</summary>
    public IReadOnlyList<uint?> CharacterIds() => [.. _seats.Select(seat => seat?.Character.CharacterId)];

    /// <summary>The slots holding characters, in rising order.</summary>
    public IReadOnlyList<byte> TakenSlots() => [.. Enumerable.Range(0, _seats.Length).Where(slot => _seats[slot] is not null).Select(slot => (byte)slot)];

    /// <summary>How many characters each team holds: the first team's, then the second's.</summary>
    public (int First, int Second) TeamSizes()
    {
        var taken = TakenSlots();
        return (taken.Count(slot => Seating.TeamOf(slot) == 1), taken.Count(slot => Seating.TeamOf(slot) == 2));
    }

    /// <summary>Starts <paramref name="match"/>: the room plays it until <see cref="EndMatch"/>, and its choice of captains is over.</summary>
    public void BeginMatch(Match match)
    {
        Match = match ?? throw new ArgumentNullException(nameof(match));
        Status = RoomStatus.Playing;
        EndCaptainChoice();
    }

    /// <summary>Starts choosing the room's captains afresh, with no character volunteering.</summary>
    public void ChooseCaptains()
    {
        _volunteers.Clear();
        IsChoosingCaptains = true;
    }

    /// <summary>Whether character <paramref name="characterId"/> volunteers as its team's captain.</summary>
    public bool Volunteers(uint characterId) => _volunteers.Contains(characterId);

    /// <summary>Has character <paramref name="characterId"/>, which a slot must hold, volunteer as its team's captain.</summary>
    public void Volunteer(uint characterId)
    {
        if (!IsChoosingCaptains || SlotOf(characterId) is null)
        {
            throw new InvalidOperationException("Only a character in the room volunteers, while the room chooses its captains.");
        }

        _volunteers.Add(characterId);
    }

    /// <summary>Takes character <paramref name="characterId"/>'s volunteering back.</summary>
    public void Withdraw(uint characterId) => _volunteers.Remove(characterId);

    /// <summary>
    /// The slots a captain of team <paramref name="team"/> may be drawn from, in rising
    /// order: those of the team's characters volunteering, or of all its characters when
    /// none volunteers; none for a team with no character.
    /// </summary>
    public IReadOnlyList<byte> CaptainPoolOf(byte team)
    {
        var onTeam = TakenSlots().Where(slot => Seating.TeamOf(slot) == team).ToArray();
        var volunteering = onTeam.Where(slot => _volunteers.Contains(_seats[slot]!.Character.CharacterId)).ToArray();
        return volunteering.Length > 0 ? volunteering : onTeam;
    }

    /// <summary>Lets go of the match: the room waits for players again.</summary>
    public void EndMatch()
    {
        Match?.Dispose();
        Match = null;
        Status = RoomStatus.Waiting;
    }

    /// <summary>Makes no character ready, as the client does itself when a match ends.</summary>
    public void ClearReady()
    {
        foreach (var seat in _seats.OfType<TakenSlot>())
        {
            seat.IsReady = false;
        }
    }

    /// <summary>Whether <paramref name="session"/>'s characters are ready to start. They always are together.</summary>
    public bool IsReady(ClientSession session) => _seats.Any(seat => seat?.Member.Session == session && seat.IsReady);

    /// <summary>Makes every character <paramref name="session"/> plays ready to start, or not.</summary>
    public void SetReady(ClientSession session, bool ready)
    {
        foreach (var seat in _seats.OfType<TakenSlot>().Where(seat => seat.Member.Session == session))
        {
            seat.IsReady = ready;
        }
    }

    /// <summary>
    /// Moves the character in each slot of <paramref name="from"/> to the slot at the same
    /// place in <paramref name="to"/>. The characters keep their weapons and whether they
    /// are ready.
    /// </summary>
    public void Move(IReadOnlyList<byte> from, IReadOnlyList<byte> to)
    {
        if (from.Count != to.Count || from.Any(slot => UseOf(slot) != SlotUse.Taken) || to.Any(slot => UseOf(slot) != SlotUse.Open))
        {
            throw new InvalidOperationException("Each character moves from its slot to an open one.");
        }

        var moving = from.Select(slot => _seats[slot]!).ToArray();
        foreach (var slot in from)
        {
            _seats[slot] = null;
        }

        for (var position = 0; position < to.Count; position++)
        {
            _seats[to[position]] = moving[position];
        }
    }

    /// <summary>Gives the character in slot <paramref name="slot"/>, which must hold one, weapon <paramref name="weaponId"/> for the match.</summary>
    public void Arm(byte slot, ushort weaponId) =>
        (_seats[slot] ?? throw new InvalidOperationException($"Slot {slot} holds no character.")).WeaponId = weaponId;

    /// <summary>Whether slot <paramref name="slot"/> belongs to the mission's own side, closed for good.</summary>
    public bool IsMissionSide(int slot) => IsMission && Seating.TeamOf(slot) == 2;

    /// <summary>Closes slot <paramref name="slot"/> to players entering, or opens it. It must hold no character.</summary>
    public void SetClosed(byte slot, bool closed)
    {
        if (_seats[slot] is not null || IsMissionSide(slot))
        {
            throw new InvalidOperationException($"Slot {slot} holds a character, or the mission's side.");
        }

        _closed[slot] = closed;
    }

    /// <summary>
    /// Sets the rules the room's match is played by, its chances, its map, and a mission's
    /// difficulty. A change of rules ends the room's choice of captains.
    /// </summary>
    public void SetOptions(GameMode gameMode, ChanceMode chanceMode, ushort mapId, byte difficulty)
    {
        if (gameMode != GameMode)
        {
            EndCaptainChoice();
        }

        GameMode = gameMode;
        ChanceMode = chanceMode;
        MapId = mapId;
        Difficulty = IsMission ? difficulty : (byte)0;
    }

    /// <summary>The room's options as everyone in it is told them, with <paramref name="difficulty"/> as the difficulty.</summary>
    public PcGameSessionChangeGameOption Options(byte difficulty) => new(MapId, GameMode, ChanceMode, difficulty);

    /// <summary>Seats <paramref name="member"/>'s characters, in order, in <paramref name="slots"/>.</summary>
    public void Seat(RoomMember member, IReadOnlyList<byte> slots)
    {
        if (slots.Count != member.Characters.Count || slots.Any(slot => UseOf(slot) != SlotUse.Open))
        {
            throw new InvalidOperationException("A connection's characters each take one open slot.");
        }

        for (var position = 0; position < slots.Count; position++)
        {
            _seats[slots[position]] = new TakenSlot(member, member.Characters[position]);
        }
    }

    /// <summary>The character in <paramref name="slot"/>, or null when the slot holds none.</summary>
    public Character? CharacterAt(int slot) => _seats[slot]?.Character;

    /// <summary>
    /// Puts <paramref name="character"/>, as it is kept now, in place of the character of the
    /// same id, in the slot it holds, and returns whether the room held it.
    /// </summary>
    public bool Refresh(Character character)
    {
        ArgumentNullException.ThrowIfNull(character);

        var held = false;
        foreach (var seat in _seats.OfType<TakenSlot>().Where(seat => seat.Character.CharacterId == character.CharacterId))
        {
            seat.Character = character;
            held = true;
        }

        return held;
    }

    /// <summary>Notes that <paramref name="speaker"/> said a line, which is every character's it plays: the client shows an emotion over each.</summary>
    public void Spoke(ClientSession speaker, DateTimeOffset now)
    {
        foreach (var seat in _seats.OfType<TakenSlot>().Where(seat => seat.Member.Session == speaker))
        {
            seat.SpokeAt = now;
        }
    }

    /// <summary>
    /// Whether <paramref name="players"/> characters can have just shown an emotion together,
    /// as the client of the one in <paramref name="slot"/> says; if so, no line said until now
    /// counts for that one again.
    /// </summary>
    /// <remarks>
    /// An emotion is a word in a line, and only the clients know the words, so what is checked
    /// is who spoke. The client reports before it sends its own player's line, which is why
    /// that player's characters need none.
    /// </remarks>
    public bool CountEmotion(byte slot, int players, DateTimeOffset now)
    {
        // The client forgets an emotion after two seconds. The rest is for the way here.
        var since = now - TimeSpan.FromSeconds(5);
        var own = _seats[slot]!;
        if (own.EmotionCountedAt is { } counted && counted > since)
        {
            since = counted;
        }

        var shown = _seats.OfType<TakenSlot>().Count(seat => seat.Member.Session == own.Member.Session || seat.SpokeAt > since);
        if (shown < players)
        {
            return false;
        }

        own.EmotionCountedAt = now;
        return true;
    }

    /// <summary>
    /// Makes the room a Super room if a character of its host's wears a necklace for one that
    /// has not expired at <paramref name="now"/>, or else an ordinary one, and returns whether
    /// that changed.
    /// </summary>
    public bool Regrade(DateTimeOffset now)
    {
        var was = IsSuper;
        IsSuper = _seats.OfType<TakenSlot>().Any(seat => seat.Member.Session == Host.Session
            && seat.Character.Worn.OptionsAt(now).Options.Any(option => option.Type == AbilityTypes.SuperRoom));
        return IsSuper != was;
    }

    /// <summary>Empties every slot <paramref name="session"/> holds, and returns them in rising order. Its characters no longer volunteer.</summary>
    public IReadOnlyList<byte> Vacate(ClientSession session)
    {
        var freed = new List<byte>();
        for (var slot = 0; slot < _seats.Length; slot++)
        {
            if (_seats[slot] is { } seat && seat.Member.Session == session)
            {
                _volunteers.Remove(seat.Character.CharacterId);
                _seats[slot] = null;
                freed.Add((byte)slot);
            }
        }

        return freed;
    }

    /// <summary>
    /// Makes the connection in the lowest slot the host, with none of its characters
    /// ready, and returns it. The room must hold someone.
    /// </summary>
    public RoomMember HandOver()
    {
        var host = _seats.OfType<TakenSlot>().First().Member;
        foreach (var seat in _seats.OfType<TakenSlot>().Where(seat => seat.Member.Session == host.Session))
        {
            // A host does not ready: it starts the match.
            seat.IsReady = false;
        }

        Host = host;
        return host;
    }

    /// <summary>The room as its members are sent it.</summary>
    public GameSessionInfo Record() => Info(maxPlayers: GameSlotInfo.SlotCount, Password);

    /// <summary>The room as the lobby lists it.</summary>
    /// <remarks>
    /// The lobby is told whether the room has a password, never what it is: the client asks
    /// a player entering for it and sends what was typed, without comparing it to anything.
    /// It lets a player try to enter while the room holds fewer characters than the listed
    /// maximum, so that is the number of slots not closed.
    /// </remarks>
    public GameSessionInfoPack Listing() =>
        GameSessionInfoPack.Listing(Info(maxPlayers: OpenCount, Password is null ? null : string.Empty));

    /// <summary>Slot <paramref name="slot"/> as <paramref name="recipient"/> is sent it.</summary>
    public GameSlotInfo SlotInfo(int slot, ClientSession recipient) => _seats[slot] is { } seat
        ? GameSlotInfo.Taken((byte)slot, Occupant(slot, seat, recipient), seat.IsReady)
        : _closed[slot] ? GameSlotInfo.Closed((byte)slot) : GameSlotInfo.Open((byte)slot);

    /// <summary>Who hosts the room, as the client is told it.</summary>
    /// <remarks>
    /// The host's player id in both fields, as the reference sessions carry it; see
    /// <see cref="GameSessionOption"/>.
    /// </remarks>
    public GameSessionOption Option(ClientSession recipient)
    {
        var hostId = Host.PlayerIdFor(recipient);
        return new GameSessionOption(hostId, hostId);
    }

    /// <summary>The answer that puts <paramref name="member"/>, already seated, in the room.</summary>
    /// <remarks>
    /// Its one byte the client reads only in a mission room, as the mission's difficulty,
    /// carries the room's difficulty there, so everyone in the room is shown the same.
    /// Elsewhere it carries the member's first slot, as the reference sessions do. The two
    /// team names are read only in arena channels, and are empty.
    /// </remarks>
    public PcGameSessionInit Reply(RoomMember member) => new(
        Record(),
        Option(member.Session),
        [.. Enumerable.Range(0, _seats.Length).Select(slot => SlotInfo(slot, member.Session))],
        IsMission ? Difficulty : FirstSlotOf(member.Session),
        TeamOneName: string.Empty,
        TeamTwoName: string.Empty);

    /// <summary>The characters in the room, in slot order, as the lobby's view of a room lists them.</summary>
    public IReadOnlyList<UserSimpleInfo> Players() =>
    [
        .. _seats.OfType<TakenSlot>().Select(seat =>
            new UserSimpleInfo(seat.Character.CharacterId, seat.Character.Name, seat.Character.Info.Level, seat.Character.Info.Gender)),
    ];

    private SlotUse UseOf(int slot) =>
        _seats[slot] is not null ? SlotUse.Taken : _closed[slot] ? SlotUse.Closed : SlotUse.Open;

    private void EndCaptainChoice()
    {
        _volunteers.Clear();
        IsChoosingCaptains = false;
    }

    private byte FirstSlotOf(ClientSession session) =>
        (byte)Array.FindIndex(_seats, seat => seat?.Member.Session == session);

    private GameSessionInfo Info(int maxPlayers, string? password) => new(
        RoomNumber: Number,
        Status: Status,
        Grade: Grade,
        Name: Name,
        GameType: GameType,
        GameMode: GameMode,
        ChanceMode: ChanceMode,
        CurrentPlayers: (byte)SeatedCount,
        MaxPlayers: (byte)maxPlayers,
        Password: password,
        MapId: MapId);

    // Everything a character in the room has for what it wears, as every client in the room
    // is sent it: its health and gauge at the start of a match follow from the same list.
    private OptionList AbilitiesOf(TakenSlot seat) => _setBonuses.AbilitiesOf(seat.Character.Worn);

    // The character in a slot, with the weapon its player picked for the match.
    private SlotOccupant Occupant(int slot, TakenSlot seat, ClientSession recipient) => new(
        seat.Member.PlayerIdFor(recipient),
        seat.Character.CharacterId,
        seat.Character.Name,
        seat.Character.Info.GuildName,
        seat.Character.Info.Level,
        Seating.TeamOf(slot),
        seat.Character.Appearance,
        seat.WeaponId,
        AbilitiesOf(seat));

    private sealed class TakenSlot(RoomMember member, Character character)
    {
        public RoomMember Member { get; } = member;

        // Put back as it is kept whenever a match pays it.
        public Character Character { get; set; } = character;

        public bool IsReady { get; set; }

        // The default weapon, 0, until the player picks another. Any the client offers is
        // kept as it is, its random pick included: the match decides what that becomes.
        public ushort WeaponId { get; set; }

        // When its player last spoke while the room waited, and when an emotion last counted for it.
        public DateTimeOffset? SpokeAt { get; set; }

        public DateTimeOffset? EmotionCountedAt { get; set; }
    }
}
