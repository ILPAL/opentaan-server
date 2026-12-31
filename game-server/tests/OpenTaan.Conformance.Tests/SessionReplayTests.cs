using System.Buffers;
using System.Buffers.Binary;
using System.Reflection;
using OpenTaan.GameServer.Channels;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Matches;
using OpenTaan.GameServer.Rooms;
using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol;
using OpenTaan.Protocol.Accounts;
using OpenTaan.Protocol.Agents;
using OpenTaan.Protocol.Bingo;
using OpenTaan.Protocol.Channels;
using OpenTaan.Protocol.Characters;
using OpenTaan.Protocol.Data;
using OpenTaan.Protocol.GamePlay;
using OpenTaan.Protocol.Guilds;
using OpenTaan.Protocol.Items;
using OpenTaan.Protocol.Lobby;
using OpenTaan.Protocol.Matches;
using OpenTaan.Protocol.Quests;
using OpenTaan.Protocol.Rooms;
using OpenTaan.Protocol.Shop;
using OpenTaan.Tests.GameServer;
using OpenTaan.Transport;

namespace OpenTaan.Tests.Conformance;

/// <summary>
/// Every recorded session, played by its participants against real sessions over
/// loopback sockets, for as long as the server handles what they send.
/// </summary>
/// <remarks>
/// <para>
/// Each participant gets a connection of its own, greeted with the handshake values the
/// session recorded, so the greeting itself is compared byte for byte along with every
/// reply. The recorded bodies are sent as they are; the frames around them are made
/// with this run's seeds, which the transport replay checks separately.
/// </para>
/// <para>
/// What a step sends is compared on the connection it goes to: the answer on the
/// sender's, and what others are told, such as a slot taken in their room, on theirs.
/// A participant is followed until it sends a packet this server does not handle yet,
/// or one whose answer goes to a participant no longer followed: both belong to later
/// stages, so the participant's remaining steps are not played. One that leaves this
/// stage while in a room ends the whole session's replay there, since what everyone
/// else does from then on can depend on what it would have done in the room. Accounts
/// are shared by everyone in the session, as they are in the server.
/// </para>
/// <para>
/// One kind of step is skipped rather than played: a login the recording refused
/// because too many had failed. The login throttle arrives with the database, so this
/// server would answer that step on its merits. The steps after it are still played,
/// and still have to match.
/// </para>
/// <para>
/// A recorded answer to a request this server handles can hold packets of later stages.
/// A recorded packet this server has no codec for is not expected; every other one is,
/// in order.
/// </para>
/// <para>
/// The lobby's player list, and the changes to its room list, are not compared, in
/// either direction. The recordings list every lobby's players as empty and never add or
/// remove a player or change a room, where this server lists the players in a lobby and
/// tells everyone in it of each player who comes or goes and of each room that opens,
/// fills or closes, to participants whose steps may be anywhere in the session. These are
/// checked through real connections in the game server's own tests. The room list a
/// lobby is entered with is compared: every recorded one is empty, as no room exists yet.
/// </para>
/// <para>
/// The list of a character's bingo cards is not compared either. The recordings give every
/// character a card and fill its place for the reward with something else, where this
/// server gives no card for nothing. Nor is a player's being told to forget its guild, which
/// the recordings never say on entering a lobby, where this server says it once to a player
/// in no guild, as its client may still show the guild of a character played before.
/// </para>
/// <para>
/// The quest list is also left out. The recordings give every character the same two
/// quests. This server gives only the quests its host sets up, and none by default.
/// </para>
/// <para>
/// A few kinds of recorded value are adjusted before comparing, and only those:
/// <list type="bullet">
///   <item>A character's appearance carries its account's gender, where the recordings
///   carry 0, a placeholder of the server they were recorded from; the client draws a
///   character's default parts by that gender. So does every new character's, and every
///   character's in a room's slots, which the recordings carry the same way.</item>
///   <item>A character has no place in the ranking and no number there, as it is new, where
///   the recordings give every one 1 for both, a placeholder.</item>
///   <item>A purchase this server refuses is answered with the client's message for an
///   error it does not explain, where the recordings answer every refusal with its message
///   for an item sold only in a PC room.</item>
///   <item>The channel list carries no level range, where the recordings carry one that
///   the server they were recorded from never applied: their new characters enter
///   channels below its minimum. This server advertises only what it applies.</item>
///   <item>A room's reply carries empty team names, where the recordings carry
///   placeholders. The client reads them only in arena channels.</item>
///   <item>In a mission room, the reply to a player entering carries the mission's
///   difficulty, as the reply to its creator does. The recordings carry the player's slot
///   there, so a player entering was shown a difficulty the room did not have.</item>
///   <item>The start of a mission lists how each character starts, and only the
///   characters, where the recordings also list the mission's own side, closed slots the
///   client skips.</item>
///   <item>The start of a match names no captain for either team, where the recordings
///   name slot 1 for the first team and slot 0 for the second. The client gives a captain
///   an extra shot with every shot in any game mode, so those named a captain for the first
///   team whenever slot 1 held a character, and none for the second, as slot 0 is on the
///   first team.</item>
/// </list>
/// Each recorded answer is decoded, those values set, and the answer encoded again, so
/// every other byte is still compared as recorded.
/// </para>
/// <para>
/// Four kinds of step end the session's replay, as this server answers them differently by
/// design. A client reporting a mission level ready before any level was asked for is not
/// answered: the recordings report level 0 ready first and ask for level 1 after, where a
/// real client asks for level 1 once it has loaded, and reports a level ready once it has
/// been told the level begins. A box a ghost catches is passed on to every client, the
/// catcher's included, where the recordings answer none. And a player giving up is not
/// passed on, since no client has anything to do with it, and the match's end pays no
/// reward yet, where the recordings pass it on and pay one. A player volunteering another
/// player's character as captain is told alone that it was not taken, where the recordings
/// tell everyone the character volunteers: the client offers the choice only for its
/// player's own characters. The match's seed and its
/// automatic card picks are drawn as the recordings have them, 0 and the first card left,
/// and the start of each turn lets no item box drop, as theirs do, nor does the server place
/// any of its own before it, as theirs never do.
/// </para>
/// <para>
/// One kind of recorded answer is not expected, as this server does not send it by design:
/// an answer that no item has expired. The client keeps only the last such answer for a
/// character, so an empty one could take the place of the items it is about to show the
/// player; this server answers only when items have expired.
/// </para>
/// <para>
/// For scripted requests, <see cref="ScriptedRequests"/> supplies the body the client
/// would send.
/// </para>
/// <para>
/// One recorded answer is replaced by design: a channel move answered with a reconnect.
/// This server keeps every channel on the connection the player already has, so it
/// answers that the player entered the channel, and the participant's recorded steps
/// after it, which reconnect, are not played. The play time the recording grants on
/// the connection it reconnects with comes ahead of that answer instead, so it is
/// expected there, with no limit, as this server is set up by default.
/// </para>
/// </remarks>
public sealed class SessionReplayTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    // The starting values the sessions were recorded with: placeholders, not a design.
    private static readonly CharacterOptions RecordedCharacterOptions = new()
    {
        CreatorParts = SessionHarness.ShippedCharacterOptions().CreatorParts,
        Start = new CharacterStart
        {
            Gold = 1_000_000,
            LeagueMoney = 1,
            Wins = 1,
            Losses = 1,
            ForceMedals = 1,
            KillMedals = 1,
            SupportMedals = 1,
        },
    };

    // The match settings the sessions were recorded with: a fixed turn wind and no item
    // boxes dropped by a turn or its shot.
    private static readonly MatchOptions RecordedMatchOptions = RecordedMatchSettings();

    // Every packet this server has a codec for, by registry id.
    private static readonly HashSet<uint> Implemented =
    [
        .. from type in typeof(ProtocolAssemblyMarker).Assembly.GetExportedTypes()
           let wireClass = type.GetCustomAttribute<WireClassAttribute>(inherit: false)
           where wireClass is not null
           select RegistryIds.Of(wireClass.Name),
    ];

    // What the replay does not compare; see the remarks.
    private static readonly HashSet<uint> NotCompared =
    [
        // This replay opens game sessions directly. The listener owns messenger sockets.
        PcGameAgentList.RegistryId,
        PcLobbyInitUserList.RegistryId,
        PcLobbyUpdateUserList.RegistryId,
        PcLobbyUpdateRoomList.RegistryId,
        PcSetBingoCardList.RegistryId,
        PcUpdateQuestList.RegistryId,
        PcNotifyChange.RegistryId,
    ];

    [Fact]
    public async Task EveryParticipantIsAnsweredAsRecordedUntilItLeavesThisStage()
    {
        Assert.SkipUnless(WireContract.Available, WireContract.Absence);

        var failures = new List<string>();
        var compared = 0;

        foreach (var session in WireContract.Sessions)
        {
            compared += await ReplayAsync(session, failures);
        }

        Assert.Empty(failures);
        Assert.True(compared > 0, "the corpus was present but no step of it was in this stage");
    }

    private static async Task<int> ReplayAsync(Session session, List<string> failures)
    {
        CryptoParameters? nextHandshake = null;
        var services = SessionHarness.Services(
            requireRegistration: session.World?.Authentication ?? false,
            gameMasters: session.World?.GmAccountEmails,
            handshakeKeys: () => new HandshakeKeys(nextHandshake!.FirstSeed, nextHandshake.SecondSeed, nextHandshake.Shift),
            characterOptions: RecordedCharacterOptions,
            channelOptions: RecordedChannelOptions(session),
            matchOptions: RecordedMatchOptions,
            random: new RecordedChance());

        var connections = new Dictionary<string, Connection>(StringComparer.Ordinal);
        var recordedValues = new RecordedValues();
        var compared = 0;

        try
        {
            for (var step = 0; step < session.Exchanges.Count; step++)
            {
                var exchange = session.Exchanges[step];
                var participant = exchange.From ?? string.Empty;
                var where = $"{session.Origin} step {step}";

                if (exchange.Event == "connect")
                {
                    await Retire(connections, participant);

                    // A connection with no handshake of its own is not a game client's.
                    nextHandshake = HandshakeFor(session, step, participant);
                    if (nextHandshake is not null)
                    {
                        connections[participant] = await SessionHarness.ConnectAsync(services, Cancel);
                    }

                    continue;
                }

                if (!connections.TryGetValue(participant, out var connection))
                {
                    continue;
                }

                if (exchange.Event == "handshake")
                {
                    Compare(failures, where, exchange.Frames[0].Body(), connection.Client.GreetingBody);
                    compared++;
                    continue;
                }

                if (exchange.Inbound is not { } inbound)
                {
                    continue;
                }

                var body = Convert.FromHexString(inbound);
                var expected = exchange.Frames
                    .Select(frame => (To: frame.To ?? participant, Body: frame.Body()))
                    .Where(frame => IsImplemented(frame.Body) && !NotCompared.Contains(RegistryIdOf(frame.Body)) && !IsUnsentByDesign(frame.Body))
                    .ToArray();

                if (!services.Dispatcher.Routes(RegistryIdOf(body)) || expected.Any(frame => !connections.ContainsKey(frame.To)))
                {
                    if (services.Rooms.RoomOf(connection.Session) is not null)
                    {
                        break;
                    }

                    await Retire(connections, participant);
                    continue;
                }

                if (IsThrottleRefusal(exchange))
                {
                    continue;
                }

                var roomNumber = services.Rooms.RoomOf(connection.Session);
                if (IsAnsweredDifferentlyByDesign(body, recordedValues, connection.Session))
                {
                    break;
                }

                await connection.Client.SendBodyAsync(ScriptedRequests.AsTheClientSendsIt(body));
                var reconnects = false;
                foreach (var (to, recorded) in expected)
                {
                    recordedValues.Learn(body, recorded);
                    if (to == participant && IsReconnect(recorded))
                    {
                        var (grant, answer) = await connection.Client.ReceiveMoveAnswerAsync();
                        CompareEnteredInstead(failures, where, recorded, grant, answer);
                        reconnects = true;
                    }
                    else
                    {
                        Compare(failures, where, recordedValues.Adjusted(recorded, roomNumber), await ReceiveComparedAsync(connections[to]));
                    }

                    compared++;
                }

                if (reconnects)
                {
                    await Retire(connections, participant);
                }
            }
        }
        finally
        {
            foreach (var participant in connections.Keys.ToArray())
            {
                await Retire(connections, participant);
            }
        }

        return compared;
    }

    // The handshake recorded for this connection: the participant's next one, before
    // any later connection of theirs.
    private static CryptoParameters? HandshakeFor(Session session, int connect, string participant) =>
        session.Exchanges
            .Skip(connect + 1)
            .Where(exchange => (exchange.From ?? string.Empty) == participant)
            .TakeWhile(exchange => exchange.Event != "connect")
            .Select(exchange => exchange.Crypto)
            .FirstOrDefault(crypto => crypto is not null);

    // The settings the sessions were recorded with: five ordinary channels and an arena
    // one, all at the address the session records. The recordings show every channel
    // empty while three players are in the first, so the capacity is large enough to
    // round them down to 0%.
    private static ChannelOptions RecordedChannelOptions(Session session) => new()
    {
        Server = new ChannelServer
        {
            Name = "Alpha",
            Type = 1,
            PublicAddress = session.AdvertisedAddress?.Ip,
            PublicPort = session.AdvertisedAddress?.Port,
        },
        List =
        [
            .. Enumerable.Range(1, 5).Select(id => new ChannelSettings { Id = (ushort)id, Name = $"Channel {id}", Capacity = 1000 }),
            new ChannelSettings { Id = 6, Name = "Arena", Mode = 7, Capacity = 1000 },
        ],
    };

    private static uint RegistryIdOf(byte[] body) => BinaryPrimitives.ReadUInt32LittleEndian(body);

    private static bool IsImplemented(byte[] body) => Implemented.Contains(RegistryIdOf(body));

    // The participant's next body that the replay compares, past any it does not.
    private static async Task<byte[]> ReceiveComparedAsync(Connection connection)
    {
        while (true)
        {
            var body = await connection.Client.ReceiveBodyAsync();
            if (!NotCompared.Contains(RegistryIdOf(body)))
            {
                return body;
            }
        }
    }

    private static DataNode WithoutLevelRanges(DataNode node) => node with
    {
        Attributes = [.. node.Attributes.Select(attribute => attribute.Name is "minLevel" or "maxLevel" ? attribute with { Value = "0" } : attribute)],
        Children = [.. node.Children.Select(WithoutLevelRanges)],
    };

    private static bool IsReconnect(byte[] recorded) =>
        RegistryIdOf(recorded) == PrChannelMoveTo.RegistryId
        && PrChannelMoveTo.TryRead(recorded).Packet is { Result: ChannelMoveResult.Reconnect };

    // A move this server answers as entered where the recording reconnects: the same
    // channel, entered, described, after a grant of play time with no limit.
    private static void CompareEnteredInstead(
        List<string> failures,
        string where,
        byte[] recorded,
        PlayTimeGrantReceived? grant,
        PrChannelMoveTo answer)
    {
        var expected = PrChannelMoveTo.TryRead(recorded).Packet!;
        if (answer is not { Result: ChannelMoveResult.Entered, Channel: { } channel }
            || answer.ChannelId != expected.ChannelId
            || channel.ChannelId != expected.ChannelId)
        {
            failures.Add($"{where}: expected the move to channel {expected.ChannelId} answered as entered, got {answer}");
        }

        if (grant is null || grant.Limits.Count == 0 || grant.Limits.Any(limit => limit.AllowedSeconds != uint.MaxValue))
        {
            failures.Add($"{where}: expected the entered move to grant play time with no limit first");
        }
    }

    // A client reporting a mission level ready that no recorded step has begun, a box a
    // ghost caught, a player giving up, or a player volunteering a character not its own
    // as captain; see the remarks.
    private static bool IsAnsweredDifferentlyByDesign(byte[] body, RecordedValues recordedValues, ClientSession sender) =>
        RegistryIdOf(body) switch
        {
            var id when id == PqGameSessionMissionLevelReady.RegistryId => !recordedValues.HasBegun(PqGameSessionMissionLevelReady.TryRead(body).Packet!.Level),
            var id when id == PqGameSessionChallengeChief.RegistryId => !sender.SelectedCharacterIds.Contains(PqGameSessionChallengeChief.TryRead(body).Packet!.CharacterId),
            var id => id == PcGamePlayEatItemBox.RegistryId || id == PcGamePlayGiveUp.RegistryId,
        };

    private static MatchOptions RecordedMatchSettings()
    {
        var options = SessionHarness.ShippedMatchOptions();
        options.ItemBoxesPerTurn = 0;
        options.PlacedItemBoxesPerTurn = 0;
        options.TurnWind = 20;
        return options;
    }

    private static bool IsUnsentByDesign(byte[] body) =>
        RegistryIdOf(body) == PcExpiredItem.RegistryId && PcExpiredItem.TryRead(body).Packet is { Items.Count: 0 };

    private static bool IsThrottleRefusal(Exchange exchange) =>
        exchange.Frames.Count == 1
        && PrUserLogin.TryRead(exchange.Frames[0].Body()).Packet is PrUserLoginFailed { Reason: LoginRefusalReason.Penalty };

    private static void Compare(List<string> failures, string where, byte[] expected, byte[] actual)
    {
        if (!expected.AsSpan().SequenceEqual(actual))
        {
            failures.Add($"{where}: expected {Convert.ToHexString(expected)}, got {Convert.ToHexString(actual)}");
        }
    }

    private static async Task Retire(Dictionary<string, Connection> connections, string participant)
    {
        if (connections.Remove(participant, out var connection))
        {
            await connection.DisposeAsync();
        }
    }

    /// <summary>
    /// What one session's recordings say about its characters and rooms, learned as it is
    /// played, and the adjustments the remarks above describe.
    /// </summary>
    private sealed class RecordedValues
    {
        private readonly Dictionary<uint, Gender> _genders = [];
        private readonly Dictionary<ushort, byte> _missionDifficulties = [];
        private readonly HashSet<byte> _levelsBegun = [];

        /// <summary>Whether room <paramref name="number"/> was recorded as created to play missions.</summary>
        public bool IsMissionRoom(ushort number) => _missionDifficulties.ContainsKey(number);

        /// <summary>Whether a recorded step began mission level <paramref name="level"/>.</summary>
        public bool HasBegun(byte level) => _levelsBegun.Contains(level);

        /// <summary>Learns from <paramref name="recorded"/>, sent in answer to <paramref name="request"/>.</summary>
        public void Learn(byte[] request, byte[] recorded)
        {
            switch (RegistryIdOf(recorded))
            {
                case var id when id == PrNewCharacter.RegistryId
                                 && PrNewCharacter.TryRead(recorded).Packet is { Catalog: { } catalog }:
                    LearnGenders(catalog);
                    break;

                case var id when id == PrUserLogin.RegistryId
                                 && PrUserLogin.TryRead(recorded).Packet is PrUserLoginSucceeded login:
                    foreach (var catalog in login.Catalogs)
                    {
                        LearnGenders(catalog);
                    }

                    break;

                // The reply to a room's creator carries the difficulty its room starts with.
                case var id when id == PcGameSessionInit.RegistryId
                                 && RegistryIdOf(request) == PqGameSessionCreate.RegistryId
                                 && PcGameSessionInit.TryRead(recorded).Packet is { Room.GameType: GameType.Mission } reply:
                    _missionDifficulties[reply.Room.RoomNumber] = reply.Difficulty;
                    break;

                case var id when id == PcGameSessionStartMissionLevel.RegistryId:
                    _levelsBegun.Add(PcGameSessionStartMissionLevel.TryRead(recorded).Packet!.Level);
                    break;
            }
        }

        /// <summary>
        /// <paramref name="recorded"/>, sent in answer to a request from a participant in room
        /// <paramref name="roomNumber"/>, or in none, with the adjustments the remarks above describe.
        /// </summary>
        public byte[] Adjusted(byte[] recorded, ushort? roomNumber)
        {
            var adjusted = new ArrayBufferWriter<byte>();
            switch (RegistryIdOf(recorded))
            {
                case var id when id == PrNewCharacter.RegistryId
                                 && PrNewCharacter.TryRead(recorded).Packet is { Catalog: { } catalog } answer:
                    // Each new character's appearance gets its account's gender, which the
                    // character's own description carries, and the character no place in the ranking.
                    var appearances = catalog.Appearances
                        .Select((appearance, position) => appearance with { Gender = catalog.Characters[position].Gender })
                        .ToArray();
                    (answer with { Catalog = new CharacterCatalog([.. catalog.Characters.Select(Unranked)], appearances) }).Write(adjusted);
                    break;

                case var id when id == PrSelectCharacter.RegistryId
                                 && PrSelectCharacter.TryRead(recorded).Packet is { } selected:
                    (selected with { Characters = [.. selected.Characters.Select(Unranked)] }).Write(adjusted);
                    break;

                // A refused purchase is answered with the client's message for an error it
                // does not explain.
                case var id when id == PrShopBuyItem.RegistryId
                                 && PrShopBuyItem.TryRead(recorded).Packet is { Status: BuyStatus.PcRoomOnly } refused:
                    (refused with { Status = BuyStatus.Failed }).Write(adjusted);
                    break;

                case var id when id == PrGetChannelList.RegistryId
                                 && PrGetChannelList.TryRead(recorded).Packet is { } list:
                    new PrGetChannelList(WithoutLevelRanges(list.Channels)).Write(adjusted);
                    break;

                case var id when id == PcGameSessionInit.RegistryId
                                 && PcGameSessionInit.TryRead(recorded).Packet is { } reply:
                    var difficulty = reply.Room.GameType == GameType.Mission
                                     && _missionDifficulties.TryGetValue(reply.Room.RoomNumber, out var missionDifficulty)
                        ? missionDifficulty
                        : reply.Difficulty;
                    new PcGameSessionInit(
                        reply.Room,
                        reply.Option,
                        [.. reply.Slots.Select(WithGender)],
                        difficulty,
                        TeamOneName: string.Empty,
                        TeamTwoName: string.Empty).Write(adjusted);
                    break;

                case var id when id == PcGameSessionUpdateSlot.RegistryId
                                 && PcGameSessionUpdateSlot.TryRead(recorded).Packet is { } update:
                    new PcGameSessionUpdateSlot(update.Change, WithGender(update.Slot), update.TeamName).Write(adjusted);
                    break;

                // A start names no captain. A mission's lists only the characters; a start
                // between teams lists both teams, as recorded.
                case var id when id == PcGameSessionStartGame.RegistryId
                                 && PcGameSessionStartGame.TryRead(recorded).Packet is { } start:
                    var isMission = roomNumber is { } number && IsMissionRoom(number);
                    new PcGameSessionStartGame(
                        start.MapId,
                        isMission ? [.. start.Players.Where(player => Seating.TeamOf(player.SlotIndex) == 1)] : start.Players,
                        start.Wind,
                        start.Field24,
                        PcGameSessionStartGame.NoCaptains,
                        start.MissionSeed).Write(adjusted);
                    break;

                default:
                    return recorded;
            }

            return adjusted.WrittenSpan.ToArray();
        }

        private static CharacterInfo Unranked(CharacterInfo character) => character with { RankPlacement = 0, RankScore = 0 };

        private void LearnGenders(CharacterCatalog catalog)
        {
            foreach (var character in catalog.Characters)
            {
                _genders[character.CharacterId] = character.Gender;
            }
        }

        // The slot, its character's appearance carrying the character's gender.
        private GameSlotInfo WithGender(GameSlotInfo slot)
        {
            if (slot.Occupant is not { } occupant || !_genders.TryGetValue(occupant.CharacterId, out var gender))
            {
                return slot;
            }

            return new GameSlotInfo(
                slot.SlotIndex,
                slot.Status,
                new SlotOccupant(
                    occupant.PlayerId,
                    occupant.CharacterId,
                    occupant.Name,
                    occupant.GuildName,
                    occupant.Level,
                    occupant.Team,
                    occupant.Appearance with { Gender = gender },
                    occupant.WeaponId,
                    occupant.Options));
        }
    }

    /// <summary>Chance as the recordings have it: a match's seed of 0, and the first of the result cards left.</summary>
    private sealed class RecordedChance : Random
    {
        public override long NextInt64(long minValue, long maxValue) => minValue;

        public override int Next(int maxValue) => 0;
    }
}
