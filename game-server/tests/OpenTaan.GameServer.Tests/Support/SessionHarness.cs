using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OpenTaan.GameServer;
using OpenTaan.GameServer.Accounts;
using OpenTaan.GameServer.Bingo;
using OpenTaan.GameServer.Channels;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Chat;
using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Friends;
using OpenTaan.GameServer.Guilds;
using OpenTaan.GameServer.Inventories;
using OpenTaan.GameServer.Lobby;
using OpenTaan.GameServer.Mail;
using OpenTaan.GameServer.Matches;
using OpenTaan.GameServer.Messenger;
using OpenTaan.GameServer.PlayTime;
using OpenTaan.GameServer.Quests;
using OpenTaan.GameServer.Rankings;
using OpenTaan.GameServer.Rooms;
using OpenTaan.GameServer.Sessions;
using OpenTaan.GameServer.Shop;
using OpenTaan.GameServer.SoulMates;
using OpenTaan.Protocol.Bingo;
using OpenTaan.Transport;

namespace OpenTaan.Tests.GameServer;

/// <summary>A running session and the client connected to it.</summary>
internal sealed record Connection(ClientSession Session, LoopbackClient Client, Task<CloseReason> Closed) : IAsyncDisposable
{
    /// <summary>Why the session ended, failing the test if it has not ended within a few seconds.</summary>
    public async Task<CloseReason> ClosedReason() => await Closed.WaitAsync(TimeSpan.FromSeconds(10));

    public ValueTask DisposeAsync() => Client.DisposeAsync();
}

/// <summary>Runs real sessions over loopback sockets.</summary>
internal static class SessionHarness
{
    public const int FixedTurnWind = 20;

    private static long _nextId;

    /// <summary>
    /// The rounds the harness hashes passwords with: far fewer than the server may start
    /// with, so that the hundreds of logins in these tests stay quick. What the rounds
    /// change is tested on its own.
    /// </summary>
    public const int FastPasswordIterations = 1_000;

    /// <summary>A hasher whose new hashes take <see cref="FastPasswordIterations"/>, for any test that needs one.</summary>
    public static PasswordHasher FastPasswords { get; } =
        new(Options.Create(new AccountOptions { PasswordIterations = FastPasswordIterations }));

    /// <summary>The character settings the server ships with, as <c>appsettings.json</c> sets them.</summary>
    public static CharacterOptions ShippedCharacterOptions() => new()
    {
        CreatorParts = [1, 3, 5, 8],
        Start = new CharacterStart(),
    };

    /// <summary>The channel settings the server ships with, as <c>appsettings.json</c> sets them.</summary>
    public static ChannelOptions ShippedChannelOptions() => new()
    {
        Server = new ChannelServer { Name = "Alpha", Type = 1 },
        List = [.. Enumerable.Range(1, 5).Select(id => new ChannelSettings { Id = (ushort)id, Name = $"Channel {id}", Capacity = 100 })],
    };

    /// <summary>The guild settings the server ships with, as <c>appsettings.json</c> sets them.</summary>
    public static GuildOptions ShippedGuildOptions() => new()
    {
        MinimumLevel = 11,
        FoundingCost = 2000,
        MostMembers = 50,
        RejoinWait = TimeSpan.FromDays(3),
        GroupNames = new Dictionary<GuildGrade, string>
        {
            [GuildGrade.Master] = "Chủ guild",
            [GuildGrade.Officer] = "Phó guild",
            [GuildGrade.Member] = "Thành viên",
        },
    };

    /// <summary>The room settings the server ships with, as <c>appsettings.json</c> sets them.</summary>
    public static RoomOptions ShippedRoomOptions() => new()
    {
        MaxPerChannel = 500,
        MaxNameLength = 128,
        MapsByChannelMode = new Dictionary<byte, IReadOnlyList<ushort>>
        {
            [ChannelSettings.NormalMode] = [.. Enumerable.Range(1, 21).Select(map => (ushort)map), 200, 201, 202, 203],
        },
        Missions = new Dictionary<ushort, byte> { [0] = 4, [1] = 5 },
        RandomMaps = new Dictionary<ushort, IReadOnlyList<ushort>>
        {
            [200] = [.. Enumerable.Range(1, 21).Select(map => (ushort)map)],
            [201] = [7, 8, 12, 14, 19, 20],
            [202] = [.. Enumerable.Range(1, 21).Select(map => (ushort)map).Except([(ushort)3, (ushort)6, (ushort)12, (ushort)15])],
            [203] = [3, 6, 12, 13, 15, 21],
        },
        RandomMapExtras = [300, 500],
        RandomWeapons = [.. Enumerable.Range(0, 12).Select(weapon => (ushort)weapon), 100, 300],
    };

    /// <summary>The shipped match settings with a fixed wind so tests can compare whole packets.</summary>
    public static MatchOptions ShippedMatchOptions() => new()
    {
        LevelReadyWait = TimeSpan.FromSeconds(10),
        LoadWait = TimeSpan.FromSeconds(5),
        LongestLoad = TimeSpan.FromSeconds(30),
        TurnWait = TimeSpan.FromSeconds(25),
        ShotWait = TimeSpan.FromSeconds(5),
        LongestShot = TimeSpan.FromSeconds(60),
        ResultWait = TimeSpan.FromSeconds(25),
        TurnWind = FixedTurnWind,
        ItemBoxesPerTurn = 1,
        ItemDropQuality = 20,
        PlacedItemBoxesPerTurn = 3,
        MostItemBoxes = 28,
        ItemBoxLowest = 100,
        ItemBoxHighest = 300,
        ItemBoxItemIds = [1, 2, 3, 1005, 1010, 1015, 1020, 1025, 1030, 1035, 1040, 1045, 1050, 5, 4, 7],
    };

    /// <summary>The rewards the server ships with, as <c>appsettings.json</c> sets them.</summary>
    public static RewardOptions ShippedRewardOptions() => new()
    {
        TeamMatchExperience = 40,
        TeamMatchGold = 120,
        TeamMatchExperiencePerKill = 25,
        TeamMatchGoldPerKill = 60,
        TeamMatchExperiencePerThousandDamage = 10,
        TeamMatchGoldPerThousandDamage = 25,
        TeamMatchGoldCap = 1000,
        WinMultiplier = 1.5,
        ForceMedalDamageThreshold = 3000,
        KillMedalKillsThreshold = 3,
        SupportMedalPointsThreshold = 500,
        AssistSupportPoints = 100,
        ItemGiftSupportPoints = 50,
        MvpBonusExperience = 100,
        MvpBonusGold = 100,
        FriendshipBonusExperience = 10,
        FriendshipBonusGold = 30,
        SoulMateWinPoints = 100,
        SoulMateLossPoints = 50,
        GuildWinPoints = 10,
        GuildLossPoints = 5,
        GuildMedalPoints = 2,
        MissionExperience = new Dictionary<ushort, IReadOnlyList<uint>> { [0] = [40, 50, 60], [1] = [80, 100, 120] },
        MissionLostShare = 0.25,
        MissionGoldPerExperience = 1.5,
        CardGoldWeight = 60,
        CardExperienceWeight = 30,
        CardMinimumPercent = 40,
        CardMaximumPercent = 120,
        CardGoldFloor = 50,
        CardExperienceFloor = 20,
        PayoutAttempts = 3,
        PayoutRetryDelay = TimeSpan.FromSeconds(2),
    };

    /// <summary>A drop table of invented items, in place of the client's, which the tests never read.</summary>
    public static ItemDrops TestItemDrops { get; } = new(
    [
        new ItemDropRow(0x0A01, MinQuality: 0, MaxQuality: 100, WeightAtMin: 10, WeightAtMax: 20),
        new ItemDropRow(0x0A02, MinQuality: 30, MaxQuality: 100, WeightAtMin: 5, WeightAtMax: 15),
        new ItemDropRow(0x0A03, MinQuality: 60, MaxQuality: 100, WeightAtMin: 1, WeightAtMax: 9),
    ]);

    /// <summary>The id of an invented bingo material, in <see cref="TestItems"/>, which <see cref="TestShop"/>'s rows 7006 and 7007 give.</summary>
    public const uint BingoMaterialId = 500_001;

    /// <summary>The id of an invented item that renames its owner's character, in <see cref="TestItems"/>.</summary>
    public const uint RenameItemId = 590_001;

    /// <summary>The id of an invented item that gives its owner's character 600 soul points, in <see cref="TestItems"/>.</summary>
    public const uint SoulPointsItemId = 591_001;

    /// <summary>
    /// The id of an invented ring, in <see cref="TestItems"/>: it is given one of the abilities
    /// 7 and 9, one of 32 to 34, and one more of those.
    /// </summary>
    public const uint RingId = 525_001;

    /// <summary>
    /// The id of an invented necklace, in <see cref="TestItems"/>: its one ability gives its
    /// wearer a fourth item slot in a match.
    /// </summary>
    public const uint NecklaceId = 523_001;

    /// <summary>A table of invented items, in place of the client's, which the tests never read.</summary>
    public static ItemTable TestItems { get; } = new(
    [
        new ItemDefinition(RenameItemId, ItemType.Rename),
        new ItemDefinition(SoulPointsItemId, ItemType.SoulPoints, SoulPoints: 600),
        new ItemDefinition(BingoMaterialId, ItemType.BingoMaterial),
        new ItemDefinition(510_001, (ItemType)12),
        new ItemDefinition(510_002, (ItemType)12),
        new ItemDefinition(520_001, (ItemType)11),
        new ItemDefinition(520_004, (ItemType)12),
        new ItemDefinition(NecklaceId, (ItemType)23, [[new OptionRange(200, 1, 1)]]),
        new ItemDefinition(RingId, (ItemType)25,
        [
            [new OptionRange(7, 5, 25), new OptionRange(9, -5, -25)],
            [new OptionRange(32, 3, 12), new OptionRange(33, 3, 12), new OptionRange(34, 3, 12)],
            [],
        ]),
    ]);

    /// <summary>The id of an invented bingo card in <see cref="TestBingo"/>, which <see cref="TestShop"/>'s row 7010 sells.</summary>
    public const uint BingoCardId = 81;

    /// <summary>
    /// Invented bingo cards, in place of the client's, which the tests never read. Card 81 is
    /// three cells wide: a free cell in the middle, a ring in the last and gems in the rest.
    /// It gives a gem three times in four, and gold otherwise.
    /// </summary>
    public static BingoCatalog TestBingo { get; } = new(
    [
        new BingoCardDefinition(
            BingoCardId,
            GridSize: 3,
            RequiredLines: 2,
            [.. Enumerable.Range(0, 9).Select(position => position switch
            {
                4 => new BingoCellDefinition(4, BingoCellKind.Free, 0, 0, 0),
                8 => new BingoCellDefinition(8, BingoCellKind.Ring, 19, 510_001, 1),
                _ => new BingoCellDefinition((byte)position, BingoCellKind.Material, (uint)(11 + position), BingoMaterialId, 2),
            })],
            [
                new BingoRewardDefinition(BingoRewardKind.Item, BingoMaterialId, Weight: 3, Quantity: 5, 0, 0, 0),
                new BingoRewardDefinition(BingoRewardKind.Gold, 9_000, Weight: 1, Quantity: 0, 0, 0, 0),
            ]),
    ],
    TestItems);

    /// <summary>A shop of invented rows, in place of the client's, which the tests never read.</summary>
    public static ShopCatalog TestShop { get; } = new(
    [
        new ShopRow(7001, ShopCurrency.Gold, 1_500, [new ShopRowItem(520_001, 1, Days: 7)]),
        new ShopRow(7002, ShopCurrency.Gold, 300, [new ShopRowItem(530_001, 5)]),
        new ShopRow(7003, ShopCurrency.Cash, 900, [new ShopRowItem(520_002, 1, Days: 30)]),
        new ShopRow(7004, ShopCurrency.LeagueMoney, 200, [new ShopRowItem(520_003, 1)]),
        new ShopRow(7005, ShopCurrency.Gold, 2_000, [new ShopRowItem(520_004, 1, Days: 7), new ShopRowItem(530_002, 2)]),
        new ShopRow(7006, ShopCurrency.Cash, 80, [new ShopRowItem(520_005, 1, Days: 7), new ShopRowItem(BingoMaterialId, 3)]),
        new ShopRow(7007, ShopCurrency.Gold, 400, [new ShopRowItem(BingoMaterialId, 20)]),
        new ShopRow(7008, ShopCurrency.Gold, 150, [new ShopRowItem(520_006, 1)], MinimumLevel: 2),
        new ShopRow(7010, ShopCurrency.Gold, 100, [], BingoCardId),
    ],
    TestItems,
    TestBingo);

    /// <summary>What sessions share, with stores and settings a test may choose.</summary>
    public static SessionServices Services(
        bool requireRegistration = true,
        IReadOnlyList<string>? gameMasters = null,
        IAccountStore? store = null,
        GameServerOptions? options = null,
        HandshakeKeySource? handshakeKeys = null,
        ICharacterStore? characterStore = null,
        CharacterOptions? characterOptions = null,
        ChannelOptions? channelOptions = null,
        PortraitOptions? portraitOptions = null,
        PlayTimeOptions? playTimeOptions = null,
        TimeProvider? time = null,
        RoomOptions? roomOptions = null,
        MatchOptions? matchOptions = null,
        Random? random = null,
        PasswordHasher? passwords = null,
        ItemDrops? itemDrops = null,
        StartPlaces? startPlaces = null,
        SetBonuses? setBonuses = null,
        MissionTurnLimits? missionTurns = null,
        RewardOptions? rewardOptions = null,
        MatchPayouts? payouts = null,
        IFriendStore? friendStore = null,
        ISoulMateStore? soulMateStore = null,
        IGuildStore? guildStore = null,
        GuildOptions? guildOptions = null,
        IRankingStore? rankingStore = null,
        Func<IPAddress>? detectAddress = null,
        ShopCatalog? shop = null,
        ItemTable? items = null,
        BingoCatalog? bingo = null,
        QuestCatalog? quests = null)
    {
        store ??= new InMemoryAccountStore();
        var memoryCharacters = characterStore as InMemoryCharacterStore
            ?? (store is InMemoryAccountStore memoryAccounts ? new InMemoryCharacterStore(memoryAccounts) : new InMemoryCharacterStore());
        characterStore ??= memoryCharacters;
        friendStore ??= new InMemoryFriendStore(memoryCharacters);
        var friends = new FriendSystem();
        var friendActions = new FriendHandlers(friendStore, friends, NullLogger<FriendHandlers>.Instance);
        var messenger = new MessengerRoutes();
        var guildSettings = Options.Create(guildOptions ?? ShippedGuildOptions());
        guildStore ??= new InMemoryGuildStore(memoryCharacters, guildSettings, time);
        var guilds = new GuildSystem(guildStore, friends, guildSettings);
        var clock = new ClientClock(time ?? TimeProvider.System);
        var soulMates = new SoulMateSystem(soulMateStore ?? new InMemorySoulMateStore(memoryCharacters, time), friends, clock);
        var rewards = Options.Create(rewardOptions ?? ShippedRewardOptions());
        var logins = new LoggedInAccounts();
        payouts ??= new MatchPayouts(characterStore, rewards, time ?? TimeProvider.System, NullLogger<MatchPayouts>.Instance);
        var mail = new MailSystem(characterStore as IMailStore ?? memoryCharacters, logins, payouts,
            time ?? TimeProvider.System, NullLogger<MailSystem>.Instance);
        var inventoryStore = characterStore as IInventoryStore ?? memoryCharacters;
        bingo ??= TestBingo;
        var abilities = new ItemAbilities(items ?? TestItems, random ?? Random.Shared);
        var accounts = new AccountHandlers(
            store,
            characterStore,
            Options.Create(new AccountOptions { RequireRegistration = requireRegistration, GameMasters = gameMasters ?? [] }),
            passwords ?? FastPasswords,
            clock,
            NullLogger<AccountHandlers>.Instance);
        var characters = new CharacterHandlers(
            characterStore,
            inventoryStore,
            abilities,
            clock,
            Options.Create(characterOptions ?? ShippedCharacterOptions()),
            NullLogger<CharacterHandlers>.Instance);

        options ??= new GameServerOptions();
        channelOptions ??= ShippedChannelOptions();
        // Never this machine's own address, so no test depends on the network it runs on.
        var address = AdvertisedAddress.Choose(
            channelOptions.Server.PublicAddress,
            options.BindAddress,
            (ushort)(channelOptions.Server.PublicPort ?? options.Port),
            detectAddress ?? (() => IPAddress.Loopback));
        var channels = new ChannelDirectory(channelOptions, address);
        var lobbies = new LobbyRoster();
        var roomSettings = Options.Create(roomOptions ?? ShippedRoomOptions());
        quests ??= QuestCatalog.None;
        var questStore = characterStore as IQuestStore ?? memoryCharacters;
        var questNews = new QuestNews(quests, questStore, clock, time ?? TimeProvider.System);
        var rooms = new RoomDirectory(
            lobbies,
            roomSettings,
            Options.Create(matchOptions ?? ShippedMatchOptions()),
            time ?? TimeProvider.System,
            random ?? new Random(1),
            itemDrops ?? TestItemDrops,
            startPlaces ?? StartPlaces.None,
            setBonuses ?? SetBonuses.None,
            missionTurns ?? MissionTurnLimits.None,
            rewards,
            payouts,
            questNews,
            friends,
            guilds,
            soulMates,
            NullLogger<RoomDirectory>.Instance);
        var questHandlers = new QuestHandlers(
            quests,
            questStore,
            questNews,
            characterStore,
            items ?? TestItems,
            abilities,
            rooms,
            payouts,
            clock,
            time ?? TimeProvider.System,
            NullLogger<QuestHandlers>.Instance);
        var bingoCards = new BingoHandlers(
            bingo,
            characterStore as IBingoStore ?? memoryCharacters,
            characterStore,
            items ?? TestItems,
            abilities,
            rooms,
            questNews,
            payouts,
            clock,
            time ?? TimeProvider.System,
            NullLogger<BingoHandlers>.Instance);

        var names = new PacketNames();
        var chat = new ChatHandlers(rooms, friends, guilds);
        var dispatcher = new PacketDispatcher(
            accounts,
            characters,
            new ChannelHandlers(
                channels,
                lobbies,
                rooms,
                friends,
                new PlayTimeGrant(Options.Create(playTimeOptions ?? new PlayTimeOptions()), time ?? TimeProvider.System),
                NullLogger<ChannelHandlers>.Instance),
            new LobbyHandlers(
                channels,
                lobbies,
                rooms,
                characterStore,
                friendActions,
                messenger,
                guilds,
                soulMates,
                mail,
                bingoCards,
                questHandlers,
                Options.Create(portraitOptions ?? new PortraitOptions()),
                NullLogger<LobbyHandlers>.Instance),
            new RoomHandlers(rooms, channels, characterStore, friendActions, roomSettings, NullLogger<RoomHandlers>.Instance),
            new MatchHandlers(rooms, channels, roomSettings, NullLogger<MatchHandlers>.Instance),
            chat,
            new InventoryHandlers(inventoryStore, characterStore, items ?? TestItems, payouts, rooms, clock, time ?? TimeProvider.System,
                NullLogger<InventoryHandlers>.Instance),
            new ShopHandlers(shop ?? TestShop, items ?? TestItems, abilities, bingo, characterStore as IShopStore ?? memoryCharacters, characterStore, rooms, clock,
                time ?? TimeProvider.System, random ?? Random.Shared, NullLogger<ShopHandlers>.Instance),
            bingoCards,
            questHandlers,
            soulMates,
            mail,
            names,
            Options.Create(options),
            NullLogger<PacketDispatcher>.Instance);

        return new SessionServices(
            dispatcher,
            names,
            options,
            handshakeKeys ?? (() => HandshakeKeys.Generate(RandomNumberGenerator.Create())),
            logins,
            channels,
            lobbies,
            rooms,
            friends,
            friendActions,
            messenger,
            new MessengerDispatcher(
                friendActions,
                chat,
                new GuildHandlers(guilds, payouts, characterStore, rooms, NullLogger<GuildHandlers>.Instance),
                soulMates,
                new UserInfoHandlers(characterStore, NullLogger<UserInfoHandlers>.Instance),
                new RankingHandlers(rankingStore ?? new InMemoryRankingStore(memoryCharacters, time), characterStore, NullLogger<RankingHandlers>.Instance)),
            guilds,
            soulMates,
            mail,
            NullLogger<ClientSession>.Instance);
    }

    /// <summary>
    /// Opens a loopback connection, runs a session on the server's end, and reads the
    /// handshake on the client's.
    /// </summary>
    /// <param name="services">What the session uses.</param>
    /// <param name="stopping">Stands in for server shutdown.</param>
    /// <param name="wrap">Wraps the server's stream, to stand in for a misbehaving network.</param>
    public static async Task<Connection> ConnectAsync(
        SessionServices services,
        CancellationToken stopping,
        Func<Stream, Stream>? wrap = null)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();

        var clientSocket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        var connecting = clientSocket.ConnectAsync((IPEndPoint)listener.LocalEndpoint, stopping);
        var serverSocket = await listener.AcceptSocketAsync(stopping);
        await connecting;
        listener.Stop();

        Stream stream = new NetworkStream(serverSocket, ownsSocket: true);
        var session = new ClientSession(
            Interlocked.Increment(ref _nextId), serverSocket.RemoteEndPoint, serverSocket.LocalEndPoint, wrap?.Invoke(stream) ?? stream, services);
        var closed = Task.Run(() => session.RunAsync(stopping), CancellationToken.None);

        var client = await LoopbackClient.AttachAsync(clientSocket);
        return new Connection(session, client, closed);
    }
}
