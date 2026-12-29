using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Rooms;
using OpenTaan.Protocol.GamePlay;
using OpenTaan.Protocol.Items;
using OpenTaan.Protocol.Matches;
using OpenTaan.Protocol.Results;
using OpenTaan.Protocol.Rooms;

namespace OpenTaan.GameServer.Matches;

/// <summary>The values a match starts with and every turn starts with, and how a result is built.</summary>
/// <remarks>
/// The default starting values come from the reference sessions, in missions and in
/// matches between teams alike. Every character starts with the same health and ammunition,
/// and in the same place unless <see cref="StartPlaces"/> has the map's own.
/// </remarks>
public static class MatchRules
{
    // The per cent of a match's own pay a Super room adds, as the client's text for its necklace says.
    private const uint SuperRoomPercent = 10;

    /// <summary>The team a mission's players are on: the room's first team.</summary>
    public const byte PlayersTeam = 1;

    /// <summary>The team a mission's own side is on, which wins when every player is out or a level runs out of turns.</summary>
    public const byte MissionsTeam = 2;

    /// <summary>
    /// The weapon a player picks to have one drawn for it at the start of each match; see
    /// <see cref="RoomOptions.RandomWeapons"/>.
    /// </summary>
    public const ushort RandomWeapon = 200;

    /// <summary>Where <see cref="CommonStart"/> is, across the map.</summary>
    public const int StartX = 200;

    /// <summary>Where <see cref="CommonStart"/> is, down the map.</summary>
    public const int StartY = 982;

    /// <summary>
    /// Where every character starts that has no place of its map's own to start at, a
    /// mission's among them.
    /// </summary>
    public static StartPoint CommonStart { get; } = new(StartX, StartY, FacesLeft: false);

    /// <summary>The value the end of every turn gives its character to keep, as the reference sessions carry.</summary>
    public const uint TurnSeed = 0;

    /// <summary>The seed the start of a match between teams carries: only a mission is laid out from one.</summary>
    public const uint NoMissionSeed = 0;

    /// <summary>
    /// The slot the server's own shot is sent for, which drops its item boxes: no
    /// character's, so no client turns its camera to it, gives anyone ammunition for it, or
    /// sends it back. Every client still reports it played back, naming this slot.
    /// </summary>
    public const byte BoxesShotSlot = 0xFE;

    /// <summary>The name of a result card that is no character's.</summary>
    public const string EmptyRewardName = "Empty";

    /// <summary>
    /// How long the client gives its player for a turn before it passes for it: a value of
    /// the client's own, which the server neither sends nor can change.
    /// </summary>
    public static TimeSpan ClientTurnLength { get; } = TimeSpan.FromMilliseconds(15_900);

    /// <summary>The delay the client counts for a turn whose whole time is used, before anything it walks or shoots: a value of the client's own.</summary>
    public const uint ClientWholeTurnDelay = 70;

    /// <summary>
    /// How long the client's camera rests on each character in its tour of them before a
    /// match: a value of the client's own. The client reports a match between teams loaded
    /// only once the tour has shown every character.
    /// </summary>
    public static TimeSpan ClientTourStep { get; } = TimeSpan.FromSeconds(2);

    /// <summary>How long the client's tour of the characters takes in a full room: one step for every slot.</summary>
    public static TimeSpan LongestClientTour { get; } = ClientTourStep * GameSlotInfo.SlotCount;

    /// <summary>
    /// The maps the client lists as random picks. It cannot load one: a match on a random
    /// pick is played on a map drawn at its start; see <see cref="RoomOptions.RandomMaps"/>.
    /// </summary>
    public static IReadOnlySet<ushort> RandomMapPicks { get; } = new HashSet<ushort> { 200, 201, 202, 203 };

    /// <summary>The name of a result card's gold.</summary>
    public const string GoldRewardName = "Gold";

    /// <summary>
    /// Whether a match played by <paramref name="gameMode"/> has a captain for each team.
    /// Only then does its start name any: the client gives a captain an extra shot with
    /// every shot, in any game mode (see <see cref="PcGameSessionStartGame.CaptainSlots"/>),
    /// so a captain named in another mode, or for one team alone, gives one side an edge.
    /// </summary>
    public static bool HasCaptains(GameMode gameMode) => gameMode is GameMode.CaptainItems or GameMode.CaptainNoItems;

    /// <summary>
    /// Whether a box caught or a bonus in a match played by <paramref name="gameMode"/> gives
    /// an item. In the other modes it fills its team's gauge instead, and its client names
    /// no item.
    /// </summary>
    public static bool GivesItems(GameMode gameMode) => gameMode is GameMode.Items or GameMode.CaptainItems;

    /// <summary>
    /// How the character in slot <paramref name="slot"/>, playing with weapon
    /// <paramref name="weaponId"/>, starts at <paramref name="start"/>. Two of its
    /// <paramref name="abilities"/> the client leaves to the server: more health for the
    /// whole match, and a gauge of the special shot that starts partly filled, once.
    /// </summary>
    public static GameSlotPlayInfo StartOf(byte slot, StartPoint start, ushort weaponId, OptionList abilities, MatchOptions options)
    {
        ArgumentNullException.ThrowIfNull(abilities);
        ArgumentNullException.ThrowIfNull(options);
        var health = Raised(options.StartingHp, abilities.ValueOf(AbilityTypes.Health), uint.MaxValue);
        return new(
            slot,
            start.X,
            start.Y,
            start.FacesLeft,
            health,
            health,
            Seed: 0,
            weaponId,
            options.MaxAmmo,
            Field3C: 0,
            StartingAmmo: (ushort)Raised(0, abilities.ValueOf(AbilityTypes.SpecialGauge), options.MaxAmmo));

        // By a whole number, and never lowered, as the client treats abilities that add.
        static uint Raised(uint from, float? by, uint most) => (uint)Math.Min(from + Math.Floor(Math.Max((double)(by ?? 0), 0)), most);
    }

    /// <summary>
    /// The start of a turn for the character in slot <paramref name="slot"/>, at a mission
    /// level's turn count <paramref name="turnCount"/>, with the turn's <paramref name="wind"/>.
    /// Its shot may drop <paramref name="itemBoxes"/> item boxes in every game mode.
    /// In a mode without items, a box caught fills its catcher's team gauge. The clients
    /// draw items at the quality <paramref name="options"/> sets. Every ghost in
    /// <paramref name="ghostMoves"/> moves on its way.
    /// </summary>
    public static PcGamePlayTurnStart TurnOf(byte slot, ushort turnCount, byte itemBoxes, int wind, MatchOptions options, IReadOnlyList<GhostMove> ghostMoves)
    {
        ArgumentNullException.ThrowIfNull(options);
        return new(
            slot,
            Field11: 0,
            unchecked((uint)wind),
            options.TurnAmmo,
            itemBoxes,
            RemovedItemBoxes: [],
            ghostMoves,
            HpUpdates: [],
            options.ItemDropQuality,
            DropQualityByTeam: [0, 0, 0],
            MissionTurnCount: turnCount);
    }

    /// <summary>
    /// The server's own shot, which drops <paramref name="boxes"/> on the field of a match
    /// between teams. It is sent for <see cref="BoxesShotSlot"/>, and its steps name the
    /// character in <paramref name="slot"/>, whose turn starts next: a client plays a step
    /// only for a slot a character sits in, and a box belongs to whoever catches it.
    /// </summary>
    public static PcGamePlayScenario BoxesShotOf(byte slot, IReadOnlyList<ItemBox> boxes)
    {
        ArgumentNullException.ThrowIfNull(boxes);
        return new(
            Direction: 0,
            BoxesShotSlot,
            new GameScenario(
                slot,
                ActionType: 0,
                [.. boxes.Select(box => new GameScenarioCommandMakeItemBox(slot, GameScenarioCommandMakeItemBox.Type, TimingTick: 0, Duration: 0, box.Id, box.X, box.Y))],
                DelayTimings: [],
                Effects: [],
                WeaponFlags: 0,
                InitialAngle: 0,
                HitSlots: [],
                Seed: 0),
            Delay: 0,
            AmmoAddition: 0,
            Integrity: default);
    }

    /// <summary>The end of the turn of the character in slot <paramref name="slot"/>.</summary>
    public static PcGamePlayTurnEnd TurnEndOf(byte slot) => new(slot, TurnSeed, TeamGauge: null);

    /// <summary>
    /// The character in slot <paramref name="slot"/> as a ghost, where it was last reported
    /// standing, <paramref name="at"/>, and facing the way it last did, <paramref name="direction"/>.
    /// </summary>
    public static PcGamePlayMakeGhost GhostOf(byte slot, (int X, int Y) at, byte direction) => new(slot, at.X, at.Y, direction);

    /// <summary>
    /// The row of a character paid <paramref name="earned"/>, in slot <paramref name="slot"/>,
    /// from where it stood, <paramref name="before"/>: its experience bar from there to where
    /// the experience takes it, a step at the beginning of each level it passes on the way,
    /// and the experience and gold earned, which the result screen shows rising from it.
    /// </summary>
    /// <remarks>
    /// The client counts the experience earned as the last step's less the first's, and a
    /// level gained when the last step's level is above the first's, so there are always two
    /// steps at least. It also puts the last step's level in the room, for everyone in it.
    /// </remarks>
    public static GameResultSlot PaidRow(byte slot, CharacterProgress before, Earning earned) =>
        PaidRow(slot, before, earned, []);

    internal static GameResultSlot PaidRow(byte slot, CharacterProgress before, Earning earned, IReadOnlyList<ResultBonus> bonuses)
    {
        var after = before.WithExperience(earned.Experience);
        var steps = new List<ExpResult> { StepAt(before.Level, before.Experience) };
        for (var level = (ushort)(before.Level + 1); level < after.Level; level++)
        {
            steps.Add(StepAt(level, LevelTable.BarAt(level)!.Value.Floor));
        }

        steps.Add(StepAt(after.Level, after.Experience));
        return new GameResultSlot(
            slot,
            after.Level,
            (int)earned.Experience,
            steps,
            earned.Gold,
            KillStat: 0,
            ForceStat: 0,
            HitRate: 0,
            SupportStat: 0,
            Bonuses: bonuses,
            ForceMedalAward: 0,
            KillMedalAward: 0,
            SupportMedalAward: 0,
            HasReward: true,
            ExpReward: earned.Experience,
            GoldReward: earned.Gold);
    }

    /// <summary>The points a match earns a character's guild: none unless its player saw the match to its end.</summary>
    internal static uint GuildPointsOf(MatchEnding ending, bool won, MedalAwards medals, RewardOptions rewards) =>
        ending != MatchEnding.Played
            ? 0
            : (uint)Math.Min(
                (won ? rewards.GuildWinPoints : rewards.GuildLossPoints)
                + ((ulong)(medals.Force + medals.Kill + medals.Support) * rewards.GuildMedalPoints),
                uint.MaxValue);

    internal static IReadOnlyList<SoulMateAward> SoulMateAwardsOf(IReadOnlyList<MatchPayment> payments, RewardOptions rewards)
    {
        var finished = payments.Where(payment => payment.Ending == MatchEnding.Played)
            .OrderBy(payment => payment.CharacterId).ToArray();
        var awards = new List<SoulMateAward>();
        for (var left = 0; left < finished.Length; left++)
        {
            var first = finished[left];
            var points = first.Won ? rewards.SoulMateWinPoints : rewards.SoulMateLossPoints;
            if (points == 0)
            {
                continue;
            }

            var team = Seating.TeamOf(first.Slot);
            for (var right = left + 1; right < finished.Length; right++)
            {
                var second = finished[right];
                if (Seating.TeamOf(second.Slot) == team)
                {
                    awards.Add(new SoulMateAward(first.CharacterId, second.CharacterId, points));
                }
            }
        }

        return awards;
    }

    // Only a unique leader with a contribution earns MVP. Damage comes first, then kills, then assists.
    internal static void AwardMvp(MatchPayment[] payments, IReadOnlyList<MatchStatistics> stats, RewardOptions rewards)
    {
        var leaders = Enumerable.Range(0, payments.Length)
            .Where(index => payments[index].Ending == MatchEnding.Played)
            .Select(index =>
            {
                var score = stats[payments[index].Slot];
                return (Index: index, Score: (score.Damage, score.Kills, score.Assists));
            })
            .Where(candidate => candidate.Score is not (0, 0, 0))
            .OrderByDescending(candidate => candidate.Score)
            .Take(2)
            .ToArray();
        if (leaders.Length == 0 || (leaders.Length == 2 && leaders[0].Score == leaders[1].Score))
        {
            return;
        }

        var index = leaders[0].Index;
        var payment = payments[index];
        var bonus = CappedBonus(payment, ResultBonus.MedalType, rewards.MvpBonusExperience, rewards.MvpBonusGold);
        if (bonus.Experience == 0 && bonus.Gold == 0)
        {
            return;
        }

        payments[index] = payment with
        {
            Experience = payment.Experience + bonus.Experience,
            Gold = payment.Gold + bonus.Gold,
            MvpBonus = bonus,
        };
    }

    /// <summary>
    /// Adds to each of <paramref name="payments"/> what the character's accessories pay for the
    /// match: a share of what the match itself pays, so it is awarded before any other bonus.
    /// </summary>
    internal static void AwardAccessories(MatchPayment[] payments, Match match, IReadOnlyList<MatchStatistics> stats)
    {
        for (var index = 0; index < payments.Length; index++)
        {
            var payment = payments[index];
            var medals = payment.Medals;
            var (experience, gold) = AccessoryBonuses.Of(
                new Earning(payment.Experience, payment.Gold),
                match.UnexpiredOptions(payment.Slot),
                new MatchDeeds(
                    payment.Won,
                    medals.Force + medals.Kill + medals.Support,
                    match.IsMission ? 0 : stats[payment.Slot].Kills,
                    WonAsCaptain: payment.Won && match.IsCaptain(payment.Slot),
                    Survived: !match.IsDead(payment.Slot)));
            var bonus = CappedBonus(payment, ResultBonus.AccessoryType, experience, gold);
            if (bonus.Experience != 0 || bonus.Gold != 0)
            {
                payments[index] = payment with
                {
                    Experience = payment.Experience + bonus.Experience,
                    Gold = payment.Gold + bonus.Gold,
                    AccessoryBonus = bonus,
                };
            }
        }
    }

    /// <summary>
    /// Adds to each of <paramref name="payments"/> what a Super room pays everyone who plays in
    /// it: a share of <paramref name="basePay"/>, what the match itself paid each, in the same order.
    /// </summary>
    internal static void AwardSuperRoom(MatchPayment[] payments, IReadOnlyList<Earning> basePay)
    {
        for (var index = 0; index < payments.Length; index++)
        {
            var payment = payments[index];
            var bonus = CappedBonus(payment, ResultBonus.AccessoryType,
                (ulong)basePay[index].Experience * SuperRoomPercent / 100, (ulong)basePay[index].Gold * SuperRoomPercent / 100);
            if (bonus.Experience != 0 || bonus.Gold != 0)
            {
                payments[index] = payment with
                {
                    Experience = payment.Experience + bonus.Experience,
                    Gold = payment.Gold + bonus.Gold,
                    SuperRoomBonus = bonus,
                };
            }
        }
    }

    internal static void AwardFriendship(MatchPayment[] payments, IReadOnlySet<(uint First, uint Second)> pairs, RewardOptions rewards)
    {
        if (pairs.Count == 0 || (rewards.FriendshipBonusExperience == 0 && rewards.FriendshipBonusGold == 0))
        {
            return;
        }

        var finished = payments.Where(payment => payment.Ending == MatchEnding.Played).ToArray();
        for (var index = 0; index < payments.Length; index++)
        {
            var payment = payments[index];
            if (payment.Ending != MatchEnding.Played)
            {
                continue;
            }

            var team = Seating.TeamOf(payment.Slot);
            var friendCount = (ulong)finished.Count(peer => Seating.TeamOf(peer.Slot) == team && pairs.Contains(
                (Math.Min(payment.CharacterId, peer.CharacterId), Math.Max(payment.CharacterId, peer.CharacterId))));
            var bonus = CappedBonus(payment, ResultBonus.FriendshipType,
                friendCount * rewards.FriendshipBonusExperience, friendCount * rewards.FriendshipBonusGold);
            if (bonus.Experience != 0 || bonus.Gold != 0)
            {
                payments[index] = payment with
                {
                    Experience = payment.Experience + bonus.Experience,
                    Gold = payment.Gold + bonus.Gold,
                    FriendshipBonus = bonus,
                };
            }
        }
    }

    private static ResultBonus CappedBonus(MatchPayment payment, byte type, ulong experience, ulong gold) => new(
        type,
        (uint)Math.Min(experience, LevelTable.MostExperience - payment.Experience),
        (uint)Math.Min(gold, uint.MaxValue - payment.Gold));

    // The client adds the award to its own total. Skip an award when that total is full.
    internal static MedalAwards MedalsOf(MatchStatistics stats, CharacterProgress before, RewardOptions rewards) => new(
        Force: stats.Damage >= rewards.ForceMedalDamageThreshold && before.ForceMedals < uint.MaxValue ? (byte)1 : (byte)0,
        Kill: stats.Kills >= rewards.KillMedalKillsThreshold && before.KillMedals < uint.MaxValue ? (byte)1 : (byte)0,
        Support: stats.Support >= rewards.SupportMedalPointsThreshold && before.SupportMedals < uint.MaxValue ? (byte)1 : (byte)0);

    // A step of the experience bar: the level, the experience, and the level's bar.
    private static ExpResult StepAt(ushort level, uint experience)
    {
        var bar = LevelTable.BarAt(level) ?? throw new ArgumentOutOfRangeException(nameof(level), $"There is no level {level}.");
        return new ExpResult(level, experience, bar.Floor, bar.Ceiling);
    }
}
