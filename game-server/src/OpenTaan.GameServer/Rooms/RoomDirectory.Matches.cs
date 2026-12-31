using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Friends;
using OpenTaan.GameServer.Matches;
using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol.Characters;
using OpenTaan.Protocol.GamePlay;
using OpenTaan.Protocol.Lobby;
using OpenTaan.Protocol.Matches;
using OpenTaan.Protocol.Results;
using OpenTaan.Protocol.Rooms;
using OpenTaan.Protocol.SoulMates;

namespace OpenTaan.GameServer.Rooms;

/// <summary>Matches: starting one, its first turns, a mission's levels, giving up, the end, and the result screen's cards. Turns are in RoomDirectory.Turns.cs.</summary>
/// <remarks>
/// <para>
/// A match lives in its room, under the same lock as every room, so what a match does and
/// what its room does, a player leaving among them, happen in one order for everyone. Its
/// waits run on their own, as timers on the server's clock: for a level's reports, for a
/// turn's shot or pass, for a shot to be played back, and for the result screen's cards.
/// Each takes the lock when it ends and finds nothing to do if the match has moved on.
/// </para>
/// <para>
/// From its start until the room waits again, a room shows as playing, in the lobby and to
/// anyone trying to enter; its waiting-room actions are dropped.
/// </para>
/// </remarks>
public sealed partial class RoomDirectory
{
    // Why a request about a match is dropped when there is none to act on.
    private const string NotInMatch = "it is in no match being played";
    private const string NotInMission = "its match is no mission";
    private const string NotOnResultScreen = "it is in no match whose result is shown";
    private readonly Dictionary<Match, CardRound> _cardRounds = [];

    private sealed class CardRound(MatchRecord record, Task<bool> matchPayment)
    {
        public MatchRecord Record { get; } = record;
        public Task<bool> MatchPayment { get; } = matchPayment;
        public HashSet<byte> Revealed { get; } = [];
    }

    /// <summary>
    /// Starts the match of the host's room, and tells everyone in it and the lobby: every
    /// character in the room starts as <see cref="MatchRules"/> says, in the mission the
    /// room plays, laid out from a seed drawn for this match, or on the map a room of teams
    /// plays.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The host's client asks only once every other player in the room is ready, and does
    /// not wait for an answer, so a start the room's rules do not allow is dropped and only
    /// logged. A mission the client might not have is never started: it would leave every
    /// client in the room without a map.
    /// </para>
    /// <para>
    /// A match between teams starts whatever the size of each team, one of them even empty:
    /// the host's client lets a game master start one so, and any host's start is taken
    /// alike. In a mode with captains, each team's is drawn as it starts, and a team with no
    /// character has none; see <see cref="ChooseCaptains"/>. A room on one of the client's
    /// random picks is played on a map drawn for the match from the pick's maps among
    /// <paramref name="maps"/>; see <see cref="RoomOptions.RandomMaps"/>. Each character
    /// starts at a place drawn for it from the map's own; see <see cref="StartPlaces"/>. The
    /// first turn waits for every client to load the match; see <see cref="ReportLoaded"/>.
    /// </para>
    /// </remarks>
    /// <param name="session">The connection asking.</param>
    /// <param name="maps">The maps a host may pick in a room of teams in the room's channel.</param>
    /// <returns>Null once started; otherwise why the request was dropped, for the log.</returns>
    public string? StartMatch(ClientSession session, IReadOnlyCollection<ushort> maps)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(maps);

        lock (_lock)
        {
            if (WaitingRoomLocked(session) is not { } room)
            {
                return NotWaiting;
            }

            if (!room.IsHost(session))
            {
                return "only the host starts the match";
            }

            if (!room.GuestsReady)
            {
                return "a guest is not ready";
            }

            return room.IsMission ? StartMissionLocked(room) : StartBetweenTeamsLocked(room, maps);
        }
    }

    /// <summary>
    /// Records that <paramref name="session"/>'s client has loaded its match, and where its
    /// characters stand, for the ghosts they may become; in a match between teams, starts the
    /// first turn once every client in the match has reported.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The client reports once, as soon as its camera has toured every character, and a turn
    /// reaching it before that would set its tour going again over the turn. So the first
    /// turn of a match between teams waits for every client, but no longer than
    /// <see cref="MatchOptions.LoadWait"/> once the first has reported: every client tours the
    /// same characters at the same pace. And no longer than <see cref="MatchOptions.LongestLoad"/>
    /// from the start in all, in case none reports. A mission's first turn waits for its
    /// first level instead.
    /// </para>
    /// <para>
    /// A report counts for its client whichever slots it names, since only the client knows
    /// it has loaded; where characters stand is taken from it only when every slot it names
    /// is one of the client's own.
    /// </para>
    /// </remarks>
    /// <returns>Null once recorded; otherwise why the report's places were dropped, for the log.</returns>
    public string? ReportLoaded(ClientSession session, PcGamePlayLoadingDone report)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(report);

        lock (_lock)
        {
            if (PlayingRoomLocked(session) is not { } room)
            {
                return NotInMatch;
            }

            var match = room.Match!;
            var stranger = report.Characters.FirstOrDefault(character => !match.IsPlayedBy(character.SlotIndex, session));
            if (stranger is null)
            {
                foreach (var character in report.Characters)
                {
                    match.Moved(character.SlotIndex, character.X, character.Y);
                }
            }

            var first = !match.AnyReady;
            if (match.Loaded(session))
            {
                if (match.EveryoneReady(MembersOf(room)))
                {
                    StartTurnLocked(room, match);
                }
                else if (first)
                {
                    var now = time.GetUtcNow();
                    var due = Min(match.Started + matchOptions.Value.LongestLoad, now + matchOptions.Value.LoadWait) - now;
                    ArmLoadWaitLocked(room, match, due > TimeSpan.Zero ? due : TimeSpan.Zero);
                }
            }

            return stranger is null ? null : $"slot {stranger.SlotIndex} is not one of its characters";
        }
    }

    /// <summary>
    /// Begins the next level of the mission <paramref name="session"/> plays, when that is
    /// the level asked for, and tells everyone in the match; or ends the match as cleared,
    /// when the last level ran and the client has no next one. See <see cref="MissionLevels"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A client asks for the first level once it has loaded the match, and for every later
    /// one, or for the clear, as it finishes playing back the shot that killed the level's
    /// last enemy. So a later level and the clear are taken only while a shot is played,
    /// and held until every client has played it: announced at once, the level's opening
    /// would start on a client still in the shot, and the end would cut its shot short.
    /// </para>
    /// <para>
    /// A level that begins waits for its first turn until every client in the match reports
    /// it ready, or for <see cref="MatchOptions.LevelReadyWait"/> at most. Whether its enemies
    /// take turns is the request's say, see <see cref="FinishEnemyTurn"/>, and so is how many
    /// turns it allows, see <see cref="Match.OutOfTurns"/>, unless the server has the mission's
    /// file: then the file's number counts, and a request with another is logged.
    /// </para>
    /// </remarks>
    /// <param name="session">The connection asking.</param>
    /// <param name="request">The request for a level, or for the clear with <see cref="PqGameSessionStartMissionLevel.NoNextLevel"/>.</param>
    /// <returns>Null once done; otherwise why the request changed nothing, for the log.</returns>
    public string? AskForLevel(ClientSession session, PqGameSessionStartMissionLevel request)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);

        lock (_lock)
        {
            if (PlayingRoomLocked(session) is not { } room)
            {
                return NotInMatch;
            }

            var match = room.Match!;
            if (match.Levels is not { } levels)
            {
                return NotInMission;
            }

            var level = request.Level;
            var advances = level == levels.Current + 1 || level == PqGameSessionStartMissionLevel.NoNextLevel;
            if (advances && match.Phase is MatchPhase.Opening or MatchPhase.Turn or MatchPhase.EnemyTurn)
            {
                return $"level {level} was asked for while no shot is played";
            }

            var answer = levels.Ask(request, out var reason);
            if (answer == LevelAnswer.Announce && levels.TurnLimit is { } limit && limit != request.TurnLimit)
            {
                LogTurnLimitDiffers(logger, room.Number, session.Id, level, request.TurnLimit, limit);
            }

            switch (answer)
            {
                case LevelAnswer.Announce when match.Phase == MatchPhase.Shot:
                    match.HoldLevel();
                    return null;

                case LevelAnswer.Announce:
                    BeginLevelLocked(room, match, levels);
                    return null;

                case LevelAnswer.Clear when match.Phase == MatchPhase.Shot:
                    match.HoldClear();
                    return null;

                case LevelAnswer.Clear:
                    EndLocked(room, match, MatchRules.PlayersTeam);
                    return null;

                default:
                    return reason;
            }
        }
    }

    /// <summary>
    /// Records that <paramref name="session"/>'s client has played the opening of
    /// <paramref name="level"/>, and starts the level's first turn once every client in the
    /// match has.
    /// </summary>
    /// <remarks>
    /// The first turn goes to everyone in the match, the players out of it included, since
    /// their clients still show it. A turn reaching a client still in the level's opening
    /// would cut the opening short and leave that client without the level's enemies.
    /// </remarks>
    /// <returns>Null once recorded; otherwise why the report changed nothing, for the log.</returns>
    public string? ReportLevelReady(ClientSession session, byte level)
    {
        ArgumentNullException.ThrowIfNull(session);

        lock (_lock)
        {
            if (PlayingRoomLocked(session) is not { } room)
            {
                return NotInMatch;
            }

            var match = room.Match!;
            if (!match.Ready(session, level, out var reason))
            {
                return reason;
            }

            if (match.EveryoneReady(MembersOf(room)))
            {
                StartTurnLocked(room, match);
            }

            return null;
        }
    }

    /// <summary>
    /// Takes every character <paramref name="session"/> plays out of its match: the turn
    /// passes on if it was one of theirs, and the match ends, lost, once every character
    /// that started it is out.
    /// </summary>
    /// <remarks>
    /// The others are told nothing: the client has no handler for a give-up sent to it. The
    /// player stays in the room, sees the match to its end, and picks its result card. See
    /// <see cref="ContinueAfterOutLocked"/> for what follows during a shot.
    /// </remarks>
    /// <returns>Null once done; otherwise why the request changed nothing, for the log.</returns>
    public string? GiveUp(ClientSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        lock (_lock)
        {
            if (PlayingRoomLocked(session) is not { } room)
            {
                return NotInMatch;
            }

            var match = room.Match!;
            if (!match.GiveUp(session))
            {
                return "its characters are out of the match already";
            }

            LogGaveUp(logger, room.Number, session.Id);
            ContinueAfterOutLocked(room, match);
            return null;
        }
    }

    /// <summary>
    /// Turns over a result card for one of <paramref name="session"/>'s characters, and tells
    /// everyone still in the room. Once every character in the room has its card, the room
    /// waits for players again.
    /// </summary>
    /// <param name="session">The connection picking.</param>
    /// <param name="slot">
    /// The slot the request names. When it is not one of the connection's, the card is for
    /// the connection's first character.
    /// </param>
    /// <param name="card">The card picked, or null for the client's automatic pick, which takes one of those left.</param>
    /// <returns>Null once picked; otherwise why the pick was refused or dropped, for the log.</returns>
    public async ValueTask<string?> PickCardAsync(ClientSession session, byte slot, byte? card)
    {
        ArgumentNullException.ThrowIfNull(session);

        Room room;
        Match match;
        CardRound round;
        byte own;
        byte picked;
        MatchCardOffer offer;
        lock (_lock)
        {
            if (!_roomOf.TryGetValue(session, out room!) || room.Match is not { IsOver: true } current
                || !_cardRounds.TryGetValue(current, out round!))
            {
                return NotOnResultScreen;
            }

            match = current;
            var slots = room.SlotsOf(session);
            own = slots.Contains(slot) ? slot : slots[0];
            var outcome = match.Cards.Pick(own, card, random);
            picked = outcome.Card;
            switch (outcome.Outcome)
            {
                case CardOutcome.Picked:
                    var character = room.CharacterAt(own)
                        ?? throw new InvalidOperationException($"A result card was picked for empty slot {own}.");
                    offer = round.Record.Cards.SingleOrDefault(candidate => candidate.CharacterId == character.CharacterId)
                        ?? throw new InvalidOperationException($"Character {character.CharacterId} has no result card offer.");
                    break;

                case CardOutcome.Taken:
                    // Only a pick the player made itself is refused: the client waits on it.
                    session.Send(new PrResultAlreadyOpend(picked, own));
                    return $"card {picked} was taken first";

                case CardOutcome.AlreadyPicked:
                    return $"the character in slot {own} has card {picked} already";

                default:
                    return $"card {picked} is not one a player may pick";
            }
        }

        // The room lock is free while the card waits for the base match and its own
        // transaction. Its reservation prevents a second pick of either the slot or card.
        (byte Slot, ushort LevelBefore)? rise = null;
        var paid = await payouts.PayCard(match.Id, offer, picked, round.MatchPayment,
            progress => rise = CardPaid(room, match, round, session, own, picked, offer, progress)).ConfigureAwait(false);
        if (paid)
        {
            // The card is paid and the next payment need not wait for its quests.
            if (rise is { } level)
            {
                try
                {
                    await quests.LevelRoseAsync(session, level.Slot, offer.CharacterId, level.LevelBefore, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    LogCardQuestsFailed(logger, exception, match.Id, offer.CharacterId);
                }
            }

            return null;
        }

        lock (_lock)
        {
            if (room.Match == match)
            {
                match.Cards.Release(own, picked);
            }
        }

        return $"card {picked} for character {offer.CharacterId} could not be paid";
    }

    private (byte Slot, ushort LevelBefore)? CardPaid(
        Room room,
        Match match,
        CardRound round,
        ClientSession player,
        byte slot,
        byte card,
        MatchCardOffer offer,
        CharacterProgress progress)
    {
        lock (_lock)
        {
            if (room.Match == match && room.SlotOf(offer.CharacterId) == slot)
            {
                SendToRoomLocked(room, new PrResultSelectCard(card, slot));
                round.Revealed.Add(slot);
                if (room.TakenSlots().All(round.Revealed.Contains))
                {
                    BackToWaitingLocked(room);
                }
            }

            var accountSlot = player.SelectedCharacterIds.ToList().IndexOf(offer.CharacterId);
            if (accountSlot < 0)
            {
                return null;
            }

            RefreshCharacterProgressLocked(player, offer.CharacterId, progress);

            if (offer.Kind == CardRewardKind.Experience)
            {
                var bar = LevelTable.BarAt(progress.Level)!.Value;
                player.Send(new PcUpdateExp((byte)accountSlot, progress.Level, progress.Experience, bar.Floor, bar.Ceiling));
                var before = LevelTable.LevelOf(progress.Experience - Math.Min(progress.Experience, offer.Amount));
                return progress.Level > before ? ((byte)accountSlot, before) : null;
            }

            player.Send(PcUpdateMoney.GoldOf((byte)accountSlot, progress.Gold));
            return null;
        }
    }

    // What a player leaving a room playing a match changes in it: everyone still in the
    // match is told its characters left. Called before they are taken out of the room.
    private void LeaveMatchLocked(Room room, ClientSession session)
    {
        if (room.Match is not { IsOver: false } match)
        {
            return;
        }

        match.Leave(session);
        foreach (var slot in room.SlotsOf(session))
        {
            SendToRoomLocked(room, new PcGamePlayLeaveUser(slot), except: session);
        }
    }

    // What the room's match does once a player has left the room, which still holds someone:
    // it goes on without the player, see ContinueAfterOutLocked, and once it is over the
    // room waits again if everyone left has a card.
    private void AfterLeavingMatchLocked(Room room)
    {
        switch (room.Match)
        {
            case { IsOver: false } match:
                ContinueAfterOutLocked(room, match);
                break;

            case { IsOver: true } match when room.TakenSlots().All(match.Cards.HasPicked):
                BackToWaitingLocked(room);
                break;
        }
    }

    // The room's members' connections.
    private static IEnumerable<ClientSession> MembersOf(Room room) => room.Members().Select(member => member.Session);

    // The room the connection is in, while it plays a match that is not over.
    private Room? PlayingRoomLocked(ClientSession session) =>
        _roomOf.TryGetValue(session, out var room) && room.Match is { IsOver: false } ? room : null;

    // Starts a mission's match: everyone in the room is told how it starts, and the lobby
    // that the room is playing.
    private string? StartMissionLocked(Room room)
    {
        if (!options.Value.Missions.TryGetValue(room.MapId, out var levels))
        {
            return $"mission {room.MapId} is not one the client lists";
        }

        var players = room.PlayersBySlot();
        var limits = missionTurns.Of(room.MapId, room.Difficulty, players.Count);
        BeginMatchLocked(room, Match.OfMission(room.MapId, new MissionLevels(levels, limits), NextSeed(), players, room.Characters(), rewards.Value, time.GetUtcNow()));
        LogMissionStarted(logger, room.Number, room.MapId, levels);
        return null;
    }

    // Starts a match between the room's teams, whatever their sizes, on its map or, for a
    // random pick, on one drawn evenly from the pick's maps, with a captain drawn for each
    // team in a mode with captains and every character at a place drawn from the map's own.
    // Its first turn waits for every client to load it.
    private string? StartBetweenTeamsLocked(Room room, IReadOnlyCollection<ushort> maps)
    {
        var map = room.MapId;
        if (MatchRules.RandomMapPicks.Contains(map))
        {
            var pool = options.Value.RandomPool(map, maps);
            if (pool.Count == 0)
            {
                return $"random pick {map} has no map to draw from in the room's channel";
            }

            map = pool[random.Next(pool.Count)];
        }

        var captains = MatchRules.HasCaptains(room.GameMode) ? DrawCaptainsLocked(room) : PcGameSessionStartGame.NoCaptains;
        var starts = startPlaces.Draw(map, room.TakenSlots(), random);
        var (first, second) = room.TeamSizes();
        var teams = new MatchTeams(room.GameMode, room.MapId, map, first == second ? (byte)first : null);
        var match = Match.BetweenTeams(teams, room.PlayersBySlot(), room.Characters(), captains, starts, rewards.Value, time.GetUtcNow());
        BeginMatchLocked(room, match);
        LogTeamMatchStarted(logger, room.Number, first, second, map, room.MapId);
        return null;
    }

    // Plays match in the room, and tells everyone in it how the match starts and the lobby
    // that the room is playing. A match between teams waits for its clients to load it from
    // before anyone hears of it.
    private void BeginMatchLocked(Room room, Match match)
    {
        var settings = matchOptions.Value;
        RegradeLocked(room);
        room.BeginMatch(match);
        if (!match.IsMission)
        {
            ArmLoadWaitLocked(room, match, settings.LongestLoad);
        }

        var players = room.PlayData(settings, match.StartOf, WeaponPlayed);
        match.KeepWeapons(players);
        SendToRoomLocked(room, new PcGameSessionStartGame(match.MapId, players, Wind: 0, Field24: 0, match.CaptainSlots, match.Seed));
        UpdateFriendLocationLocked(room, FriendLocation.Game);
        lobbies.Tell(room.ChannelId, new PcLobbyUpdateRoomList([room.Listing()]));
    }

    // The weapon a character plays its match with: the one it picked or, for the random pick,
    // one drawn evenly for it alone. The room keeps the pick, so its next match draws again.
    private ushort WeaponPlayed(ushort picked)
    {
        var weapons = options.Value.RandomWeapons;
        return picked == MatchRules.RandomWeapon ? weapons[random.Next(weapons.Count)] : picked;
    }

    // Begins the level the mission has just moved to, and tells everyone in the match. The
    // wait for its reports runs from before anyone hears of the level.
    private void BeginLevelLocked(Room room, Match match, MissionLevels levels)
    {
        var level = levels.Current;
        match.LevelBegan();
        match.Arm(time.CreateTimer(_ => LevelWaitElapsed(room, match, level), null, matchOptions.Value.LevelReadyWait, Timeout.InfiniteTimeSpan));
        SendToRoomLocked(room, new PcGameSessionStartMissionLevel(level));
    }

    // Starts the first turn of the match, or of the mission level running; see
    // Match.StartTurn for whose it is.
    private void StartTurnLocked(Room room, Match match)
    {
        var slot = match.StartTurn();
        ArmTurnWaitLocked(room, match);
        SendTurnStartLocked(room, match, slot);
        if (match.Levels is { } levels)
        {
            LogLevelTurnStarted(logger, room.Number, levels.Current, slot);
        }
        else
        {
            LogMatchTurnStarted(logger, room.Number, slot);
        }
    }

    // Ends the match with winningTeam the winner: everyone still in the room is sent the
    // rewards, then the result, which builds the result screen from them, and the room
    // waits for the cards. The result shows what the match pays each character, which is
    // kept after, away from this lock; see Paid.
    private void EndLocked(Room room, Match match, byte winningTeam)
    {
        // The wait for the cards runs from before anyone hears of the end.
        match.End();
        match.Arm(time.CreateTimer(_ => ResultWaitElapsed(room, match), null, matchOptions.Value.ResultWait, Timeout.InfiniteTimeSpan));
        room.ClearReady();
        var rewardSettings = rewards.Value;
        var stats = Enumerable.Range(0, GameSlotInfo.SlotCount).Select(slot => match.StatsOf((byte)slot)).ToArray();
        var finishers = match.Characters().Where(started => match.EndingOf(started.Slot) == MatchEnding.Played)
            .Select(started => started.CharacterId).ToArray();
        var pairs = friends.ConfirmedPairs(finishers);
        var payments = PaymentsOf(room, match, winningTeam, stats, rewardSettings, pairs);
        var characters = room.CharacterIds();
        Earning[] basePay = [.. payments.Select(payment => new Earning(payment.Experience, payment.Gold))];

        // Card offers use base match pay; result bonuses are added to the match payment afterward.
        var cards = CardRewards.DoubleGold(CardRewards.Roll(characters, payments, rewardSettings, random), match.WearsNecklace);
        MatchRules.AwardAccessories(payments, match, stats);
        if (room.IsSuper)
        {
            MatchRules.AwardSuperRoom(payments, basePay);
        }

        if (!match.IsMission)
        {
            MatchRules.AwardMvp(payments, stats, rewardSettings);
        }

        MatchRules.AwardFriendship(payments, pairs, rewardSettings);

        SendToRoomLocked(room, CardRewards.PacketOf(characters, cards));
        SendToRoomLocked(room, new PcGameSessionEndGame(ResultOf(room, winningTeam, payments, stats), EndGameMode: 0));
        UpdateFriendLocationLocked(room, FriendLocation.Result);

        var record = new MatchRecord(
            match.Id,
            room.Number,
            room.ChannelId,
            match.MapId,
            match.IsMission ? room.Difficulty : null,
            winningTeam,
            match.Started,
            time.GetUtcNow(),
            payments)
        {
            Cards = cards,
            SoulMateAwards = MatchRules.SoulMateAwardsOf(payments, rewardSettings),
            Quests = quests.Book,
        };
        var players = match.Characters().DistinctBy(started => started.CharacterId).ToDictionary(started => started.CharacterId, started => started.Player);
        var guildsEarned = false;
        var payment = payouts.Pay(
            record,
            kept =>
            {
                guildsEarned = kept.Values.Any(progress => progress.GuildPoints is not null);
                Paid(record, players, kept);
            },
            afterwards: () => guildsEarned ? guilds.ShowStandingsAsync() : Task.CompletedTask);
        _cardRounds.Add(match, new CardRound(record, payment));
        LogMatchEnded(
            logger,
            room.Number,
            !match.IsMission ? $"team {winningTeam} won"
            : winningTeam == MatchRules.PlayersTeam ? "the mission was cleared"
            : match.OutOfTurns ? $"the mission was lost: level {match.Levels!.Current} ran out of turns, {match.Levels.TurnLimit} in all"
            : "the mission was lost");
    }

    // What the match pays each character that started it. A character whose player saw the
    // match to its end is paid, alive or a ghost, and counts its team's result, as its client
    // does; one whose player gave up is paid nothing and counts its team's result too; one
    // whose player left is paid nothing and counts the match lost, as its client counts
    // nothing. A mission pays by its own number, its difficulty and whether it was cleared,
    // the same to every player. A match between teams pays for kills, damage and the team's
    // result, and awards medals for reaching the thresholds for damage, kills and support points.
    private static MatchPayment[] PaymentsOf(Room room, Match match, byte winningTeam, IReadOnlyList<MatchStatistics> stats,
        RewardOptions rewards, IReadOnlySet<(uint First, uint Second)> pairs) =>
    [
        .. match.Characters().Select(started =>
        {
            var ending = match.EndingOf(started.Slot);
            var won = ending != MatchEnding.Left && Seating.TeamOf(started.Slot) == winningTeam;
            var earned = ending != MatchEnding.Played ? default
                : match.IsMission ? rewards.Mission(match.MapId, room.Difficulty, cleared: winningTeam == MatchRules.PlayersTeam)
                : rewards.BetweenTeams(won, stats[started.Slot]);
            var medals = ending == MatchEnding.Played && !match.IsMission && room.CharacterAt(started.Slot) is { } character
                ? MatchRules.MedalsOf(stats[started.Slot], CharacterProgress.Of(character.Info), rewards)
                : default;
            return new MatchPayment(started.CharacterId, started.Slot, ending, won, earned.Experience, earned.Gold)
            {
                Medals = medals,
                GuildPoints = MatchRules.GuildPointsOf(ending, won, medals, rewards),
                Deeds = ending == MatchEnding.Played
                    ? match.DeedsOf(started.Slot, stats[started.Slot].Kills, pairs.Any(pair => pair.First == started.CharacterId || pair.Second == started.CharacterId))
                    : null,
            };
        }),
    ];

    // Each character still in the room shows its statistics and awards. A character that
    // played to the end also shows how far its experience took it.
    private static GameResult ResultOf(Room room, byte winningTeam, IReadOnlyList<MatchPayment> payments, IReadOnlyList<MatchStatistics> stats) => new(
        winningTeam,
        [
            .. Enumerable.Range(0, GameSlotInfo.SlotCount).Select(slot =>
            {
                var place = (byte)slot;
                if (room.CharacterAt(slot) is not { } character)
                {
                    return GameResultSlot.Empty(place);
                }

                var payment = payments.FirstOrDefault(paid => paid.Slot == place && paid.CharacterId == character.CharacterId);
                var row = payment is { Ending: MatchEnding.Played }
                    ? MatchRules.PaidRow(
                        place,
                        CharacterProgress.Of(character.Info),
                        new Earning(payment.Experience, payment.Gold),
                        payment.Bonuses)
                    : GameResultSlot.NothingEarned(place, character.Info.Level);
                var statistics = payment is null ? default : stats[slot];
                var medals = payment?.Medals ?? default;
                return row with
                {
                    KillStat = statistics.Kills,
                    ForceStat = statistics.Damage,
                    HitRate = statistics.HitRate,
                    SupportStat = statistics.Assists,
                    ForceMedalAward = medals.Force,
                    KillMedalAward = medals.Kill,
                    SupportMedalAward = medals.Support,
                };
            }),
        ],
        WinnerPointDelta: 0,
        LoserPointDelta: 0);

    // What a match paid is kept: each of its characters a connection still plays is put
    // back in the room it is in as it is kept now, so that a player entering later is shown
    // its level, and a character that played the match to its end is told its experience,
    // gold and any change to its Soul Points, which the client keeps only from these packets,
    // what it earned its guild, and what changed about its quests. The client counts the
    // match won or lost and adds the medals from the result itself.
    private void Paid(MatchRecord record, IReadOnlyDictionary<uint, ClientSession> players, IReadOnlyDictionary<uint, CharacterProgress> kept)
    {
        lock (_lock)
        {
            foreach (var payment in record.Payments)
            {
                var player = players[payment.CharacterId];
                var accountSlot = player.SelectedCharacterIds.ToList().IndexOf(payment.CharacterId);
                if (!kept.TryGetValue(payment.CharacterId, out var progress) || accountSlot < 0)
                {
                    // Deleted, or no longer played by that connection: nothing of it is held.
                    continue;
                }

                RefreshCharacterProgressLocked(player, payment.CharacterId, progress);

                if (payment.Ending == MatchEnding.Played)
                {
                    var bar = LevelTable.BarAt(progress.Level)!.Value;
                    player.Send(new PcUpdateExp((byte)accountSlot, progress.Level, progress.Experience, bar.Floor, bar.Ceiling));
                    player.Send(PcUpdateMoney.GoldOf((byte)accountSlot, progress.Gold));
                    if (progress.SoulPoints is { } soulPoints)
                    {
                        player.Send(new PcSoulMateUpdateSoulPoint(payment.CharacterId, soulPoints));
                    }

                    if (progress.GuildPoints is { } guildPoints)
                    {
                        guilds.PointsEarned(payment.CharacterId, guildPoints);
                    }

                    if (progress.Quests is { } gains)
                    {
                        quests.Send(player, (byte)accountSlot, gains);
                    }
                }
            }
        }
    }

    private void RefreshCharacterProgressLocked(ClientSession player, uint characterId, CharacterProgress progress)
    {
        guilds.LevelChanged(characterId, progress.Level);
        if (!_roomOf.TryGetValue(player, out var room) || room.SlotOf(characterId) is not { } slot)
        {
            return;
        }

        var character = room.CharacterAt(slot)!;
        room.Refresh(character.WithProgress(progress));
        if (progress.Level > character.Info.Level)
        {
            soulMates.LevelChanged(characterId, progress.Level);
        }
    }

    private void BackToWaitingLocked(Room room)
    {
        if (room.Match is { } match)
        {
            _cardRounds.Remove(match);
        }

        room.EndMatch();
        RegradeLocked(room);
        UpdateFriendLocationLocked(room, FriendLocation.Room);
        lobbies.Tell(room.ChannelId, new PcLobbyUpdateRoomList([room.Listing()]));
        LogWaitingAgain(logger, room.Number);
    }

    private void LevelWaitElapsed(Room room, Match match, byte level)
    {
        lock (_lock)
        {
            if (room.Match != match || !match.AwaitsTurn || match.Levels?.Current != level)
            {
                return;
            }

            var late = match.NotReady(MembersOf(room));
            LogLevelWaitElapsed(logger, room.Number, level, string.Join(", ", late.Select(member => member.Id)));
            StartTurnLocked(room, match);
        }
    }

    private void ArmLoadWaitLocked(Room room, Match match, TimeSpan due)
    {
        var step = match.Step;
        match.Arm(time.CreateTimer(_ => LoadWaitElapsed(room, match, step), null, due, Timeout.InfiniteTimeSpan));
    }

    // Not every client reported the match loaded in time: its first turn starts without
    // waiting for the rest.
    private void LoadWaitElapsed(Room room, Match match, int step)
    {
        lock (_lock)
        {
            if (room.Match != match || match.Step != step || !match.AwaitsTurn)
            {
                return;
            }

            var late = match.NotReady(MembersOf(room));
            LogLoadWaitElapsed(logger, room.Number, string.Join(", ", late.Select(member => member.Id)));
            StartTurnLocked(room, match);
        }
    }

    private void ResultWaitElapsed(Room room, Match match)
    {
        lock (_lock)
        {
            if (room.Match == match)
            {
                BackToWaitingLocked(room);
            }
        }
    }

    // Any of the 2^32 values, evenly.
    private uint NextSeed() => (uint)random.NextInt64(0, 1L << 32);

    [LoggerMessage(Level = LogLevel.Information, Message = "Room {RoomNumber} started mission {MissionId}, of {Levels} levels")]
    private static partial void LogMissionStarted(ILogger logger, ushort roomNumber, ushort missionId, byte levels);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Room {RoomNumber} started a match of {FirstTeam} against {SecondTeam} on map {MapId}, for the room's map {RoomMapId}")]
    private static partial void LogTeamMatchStarted(ILogger logger, ushort roomNumber, int firstTeam, int secondTeam, ushort mapId, ushort roomMapId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Room {RoomNumber}: level {Level}'s first turn went to slot {Slot}")]
    private static partial void LogLevelTurnStarted(ILogger logger, ushort roomNumber, byte level, byte slot);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Room {RoomNumber}: connection {Connection} says level {Level} allows {Asked} turns, and the mission's file {Allowed}; the file's number counts")]
    private static partial void LogTurnLimitDiffers(ILogger logger, ushort roomNumber, long connection, byte level, uint asked, uint allowed);

    [LoggerMessage(Level = LogLevel.Information, Message = "Room {RoomNumber}: the match's first turn went to slot {Slot}")]
    private static partial void LogMatchTurnStarted(ILogger logger, ushort roomNumber, byte slot);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Room {RoomNumber}: level {Level}'s first turn started without a report from connections {Connections}")]
    private static partial void LogLevelWaitElapsed(ILogger logger, ushort roomNumber, byte level, string connections);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Room {RoomNumber}: the match's first turn started without connections {Connections} reporting it loaded")]
    private static partial void LogLoadWaitElapsed(ILogger logger, ushort roomNumber, string connections);

    [LoggerMessage(Level = LogLevel.Information, Message = "Room {RoomNumber}: connection {ConnectionId} gave up its match")]
    private static partial void LogGaveUp(ILogger logger, ushort roomNumber, long connectionId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Room {RoomNumber}'s match ended: {Outcome}")]
    private static partial void LogMatchEnded(ILogger logger, ushort roomNumber, string outcome);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Match {MatchId}'s card paid character {CharacterId} but its quests must wait for the lobby")]
    private static partial void LogCardQuestsFailed(ILogger logger, Exception exception, Guid matchId, uint characterId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Room {RoomNumber} waits for players again")]
    private static partial void LogWaitingAgain(ILogger logger, ushort roomNumber);
}
