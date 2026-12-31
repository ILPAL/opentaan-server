using System.Net;
using System.Security.Cryptography;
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
using OpenTaan.GameServer.Shop;
using OpenTaan.GameServer.Sessions;
using OpenTaan.GameServer.SoulMates;
using OpenTaan.GameServer.Storage;
using OpenTaan.Protocol.Characters;
using OpenTaan.Transport;

// A command on files of the client's data runs in place of the server, needing neither a
// database nor settings. It finds the files it names as the server finds those its settings
// name, from the folder the server starts in, its content root, up.
if (ClientDataCommand.Names(args))
{
    var contentRoot = Directory.GetCurrentDirectory();
    return ClientDataCommand.Run(args, Console.Out, Console.Error, path => LocalFiles.LocateFileOrFolder(path, contentRoot));
}

var builder = Host.CreateApplicationBuilder(args);

// In a container, every secret is a file in /run/secrets, read as a setting named after
// the file: the database password is db_password. There is no such folder elsewhere.
builder.Configuration.AddKeyPerFile(directoryPath: "/run/secrets", optional: true);

builder.Services
    .AddOptions<GameServerOptions>()
    .Bind(builder.Configuration.GetSection(GameServerOptions.Section))
    .Validate(o => o.Port is > 0 and <= 65535, "GameServer:Port must be between 1 and 65535")
    .Validate(o => IPAddress.TryParse(o.BindAddress, out _), "GameServer:BindAddress must be an IP address")
    .Validate(o => o.MaxConnections > 0 && o.MaxConnectionsPerAddress > 0, "GameServer connection limits must be positive")
    .Validate(o => o.IdleTimeout > TimeSpan.Zero && o.SendTimeout > TimeSpan.Zero, "GameServer timeouts must be positive")
    .Validate(o => o.SendQueueCapacity > 0, "GameServer:SendQueueCapacity must be positive")
    .Validate(
        o => !o.DropUnhandledPackets || builder.Environment.IsDevelopment(),
        "GameServer:DropUnhandledPackets can be turned on only in the Development environment: " +
        "with it on, a request this server cannot answer leaves the client waiting forever")
    .ValidateOnStart();

builder.Services
    .AddOptions<AccountOptions>()
    .Bind(builder.Configuration.GetSection(AccountOptions.Section))
    .Validate(
        o => o.RequireRegistration || builder.Environment.IsDevelopment(),
        "Accounts:RequireRegistration can be turned off only in the Development environment: " +
        "with it off, anyone can log in to any account")
    .ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<AccountOptions>, AccountOptionsValidation>();

builder.Services
    .AddOptions<CharacterOptions>()
    .Bind(builder.Configuration.GetSection(CharacterOptions.Section))
    .Validate(
        o => o.CreatorParts.Count > 0
             && o.CreatorParts.All(part => part is >= 0 and < AppearanceSlot.Count)
             && o.CreatorParts.Distinct().Count() == o.CreatorParts.Count,
        $"Characters:CreatorParts must list distinct appearance parts from 0 to {AppearanceSlot.Count - 1}")
    .ValidateOnStart();

builder.Services
    .AddOptions<GuildOptions>()
    .Bind(builder.Configuration.GetSection(GuildOptions.Section))
    .ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<GuildOptions>, GuildOptionsValidation>();

builder.Services
    .AddOptions<RankingOptions>()
    .Bind(builder.Configuration.GetSection(RankingOptions.Section))
    .ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<RankingOptions>, RankingOptionsValidation>();

builder.Services
    .AddOptions<ChannelOptions>()
    .Bind(builder.Configuration.GetSection(ChannelOptions.Section))
    .Validate(o => o.List.Count > 0, "Channels:List must name at least one channel")
    .Validate(
        o => o.List.All(channel => channel.Id is not (0 or ushort.MaxValue))
             && o.List.Select(channel => channel.Id).Distinct().Count() == o.List.Count,
        "Channels:List ids must be distinct, and neither 0 nor 65535, which the client uses to mean no channel")
    .Validate(o => o.List.All(channel => channel.Name.Length > 0), "Channels:List names must not be empty")
    .Validate(o => o.List.All(channel => channel.Capacity > 0), "Channels:List capacities must be positive")
    .Validate(
        o => string.IsNullOrEmpty(o.Server.PublicAddress) || AdvertisedAddress.IsIPv4(o.Server.PublicAddress),
        "Channels:Server:PublicAddress must be an IPv4 address written out in full: the client has no room for a name")
    .Validate(o => o.Server.PublicPort is null or (> 0 and <= 65535), "Channels:Server:PublicPort must be between 1 and 65535")
    .ValidateOnStart();

builder.Services
    .AddOptions<PortraitOptions>()
    .Bind(builder.Configuration.GetSection(PortraitOptions.Section))
    .PostConfigure(o => o.Folder = string.IsNullOrEmpty(o.Folder)
        ? null
        : Path.GetFullPath(o.Folder, builder.Environment.ContentRootPath));

builder.Services
    .AddOptions<RoomOptions>()
    .Bind(builder.Configuration.GetSection(RoomOptions.Section))
    .Validate(o => o.MaxPerChannel > 0, "Rooms:MaxPerChannel must be positive")
    .Validate(
        o => o.MaxNameLength is > 0 and <= RoomOptions.LongestNameAllowed,
        $"Rooms:MaxNameLength must be between 1 and {RoomOptions.LongestNameAllowed}, so that every room reply fits a frame")
    .Validate(o => o.MissionsProblem() is null, $"{RoomOptions.Section}:Missions must list mission {Room.FirstMission}, with 1 to {RoomOptions.MaxMissionLevels} levels for each mission")
    .Validate(o => o.RandomWeaponsCanBeDrawn, $"{RoomOptions.Section}:RandomWeapons must list at least one weapon, and never {MatchRules.RandomWeapon}, the random pick itself")
    .ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<RoomOptions>, RoomMapsValidation>();

var matchSettings = builder.Configuration.GetSection(MatchOptions.Section);
builder.Services
    .AddOptions<MatchOptions>()
    .Bind(matchSettings)
    .ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<MatchOptions>, MatchOptionsValidation>();

builder.Services
    .AddOptions<RewardOptions>()
    .Bind(builder.Configuration.GetSection(RewardOptions.Section))
    .ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<RewardOptions>, RewardOptionsValidation>();

var itemDrops = ItemDrops.LoadConfigured(
    matchSettings,
    builder.Environment.ContentRootPath,
    out var itemDropsFound,
    out var itemDropsProblem);
if (itemDrops is null)
{
    Console.Error.WriteLine(itemDropsProblem);
    return 1;
}

var startPlaces = StartPlaces.LoadConfigured(
    matchSettings,
    builder.Environment.ContentRootPath,
    out var startPlacesFound,
    out var startPlacesProblem);
if (startPlaces is null)
{
    Console.Error.WriteLine(startPlacesProblem);
    return 1;
}

builder.Services.AddSingleton(provider =>
{
    var log = provider.GetRequiredService<ILogger<StartPlaces>>();
    if (startPlacesFound is null)
    {
        log.LogInformation("Every character starts in one place on every map: {Setting} names no file of the maps' own places",
            $"{MatchOptions.Section}:{nameof(MatchOptions.StartPlacesFile)}");
    }
    else
    {
        log.LogInformation("The maps with their own start places are {Count}, from {Source}", startPlaces.Count, startPlacesFound);
    }

    return startPlaces;
});

var missionTurns = MissionTurnLimits.LoadConfigured(
    builder.Configuration.GetSection(RoomOptions.Section),
    builder.Environment.ContentRootPath,
    out var missionTurnsProblem);
if (missionTurns is null)
{
    Console.Error.WriteLine(missionTurnsProblem);
    return 1;
}

builder.Services.AddSingleton(provider =>
{
    var log = provider.GetRequiredService<ILogger<MissionTurnLimits>>();
    if (missionTurns.Sources.Count == 0)
    {
        log.LogInformation("The clients say how many turns a mission's levels allow: {Setting} names no file of a mission",
            $"{RoomOptions.Section}:{nameof(RoomOptions.MissionFiles)}");
    }

    foreach (var (mission, source) in missionTurns.Sources)
    {
        log.LogInformation("How many turns the levels of mission {Mission} allow comes from {Source}", mission, source);
    }

    return missionTurns;
});

var itemTable = ItemTable.LoadConfigured(
    builder.Configuration.GetSection(ItemOptions.Section),
    builder.Environment.ContentRootPath,
    out var itemTableFound,
    out var itemTableProblem);
if (itemTable is null)
{
    Console.Error.WriteLine(itemTableProblem);
    return 1;
}

builder.Services.AddSingleton(provider =>
{
    var log = provider.GetRequiredService<ILogger<ItemTable>>();
    if (itemTableFound is null)
    {
        log.LogInformation("No item can be used: {Setting} names no file of the client's items",
            $"{ItemOptions.Section}:{nameof(ItemOptions.DefinitionsFile)}");
    }
    else
    {
        log.LogInformation("The client's items are {Count}, from {Source}", itemTable.Count, itemTableFound);
        if (!itemTable.KnowsSoulPoints)
        {
            log.LogWarning("Items that give soul points cannot be used: the file {Setting} names does not say how many, as one converted by an older server does not. Convert it again",
                $"{ItemOptions.Section}:{nameof(ItemOptions.DefinitionsFile)}");
        }
    }

    return itemTable;
});

var quests = QuestCatalog.LoadConfigured(
    builder.Configuration.GetSection(QuestOptions.Section),
    builder.Environment.ContentRootPath,
    itemTable,
    builder.Configuration.GetSection(RoomOptions.Section),
    out var questsFound,
    out var questsProblem);
if (quests is null)
{
    Console.Error.WriteLine(questsProblem);
    return 1;
}

builder.Services.AddSingleton(provider =>
{
    var log = provider.GetRequiredService<ILogger<QuestCatalog>>();
    if (questsFound is null)
    {
        log.LogInformation("There are no quests: {Setting} names no file of them", $"{QuestOptions.Section}:{nameof(QuestOptions.File)}");
    }
    else
    {
        log.LogInformation("The quests are {Count}, from {Source}", quests.Count, questsFound);
    }

    return quests;
});

var setBonuses = SetBonuses.LoadConfigured(
    builder.Configuration.GetSection(ItemOptions.Section),
    builder.Environment.ContentRootPath,
    itemTable,
    out var setBonusesFound,
    out var setBonusesProblem);
if (setBonuses is null)
{
    Console.Error.WriteLine(setBonusesProblem);
    return 1;
}

builder.Services.AddSingleton(provider =>
{
    var log = provider.GetRequiredService<ILogger<SetBonuses>>();
    if (setBonusesFound is null)
    {
        log.LogInformation("The server gives no set bonuses: {Setting} names no file of them",
            $"{ItemOptions.Section}:{nameof(ItemOptions.SetBonusesFile)}");
    }
    else
    {
        log.LogInformation("The sets of clothes with bonuses are {Count}, from {Source}", setBonuses.Count, setBonusesFound);
        if (!itemTable.KnowsCategories)
        {
            log.LogWarning("No clothes make a set: the file {Setting} names says no item's category, as one converted by an older server does. Convert it again",
                $"{ItemOptions.Section}:{nameof(ItemOptions.DefinitionsFile)}");
        }
    }

    return setBonuses;
});

var bingo = BingoCatalog.LoadConfigured(
    builder.Configuration.GetSection(BingoOptions.Section),
    builder.Environment.ContentRootPath,
    itemTable,
    out var bingoFound,
    out var bingoProblem);
if (bingo is null)
{
    Console.Error.WriteLine(bingoProblem);
    return 1;
}

builder.Services.AddSingleton(provider =>
{
    var log = provider.GetRequiredService<ILogger<BingoCatalog>>();
    if (bingoFound is null)
    {
        log.LogInformation("There are no bingo cards: {Setting} names no file of them", $"{BingoOptions.Section}:{nameof(BingoOptions.CardsFile)}");
    }
    else
    {
        log.LogInformation("The bingo cards are {Count}, from {Source}", bingo.Count, bingoFound);
    }

    return bingo;
});

var shop = ShopCatalog.LoadConfigured(
    builder.Configuration.GetSection(ShopOptions.Section),
    builder.Environment.ContentRootPath,
    itemTable,
    bingo,
    out var shopFound,
    out var shopProblem);
if (shop is null)
{
    Console.Error.WriteLine(shopProblem);
    return 1;
}

builder.Services.AddSingleton(provider =>
{
    var log = provider.GetRequiredService<ILogger<ShopCatalog>>();
    if (shopFound is null)
    {
        log.LogInformation("The shop sells nothing: {Setting} names no file of its rows", $"{ShopOptions.Section}:{nameof(ShopOptions.CatalogFile)}");
    }
    else
    {
        log.LogInformation("The shop sells {Count} rows, from {Source}", shop.Count, shopFound);
    }

    if (shop.BingoRowsLeftOut > 0)
    {
        log.LogWarning("The shop leaves out {Count} rows that sell a bingo card: {Setting} names no file of the cards",
            shop.BingoRowsLeftOut, $"{BingoOptions.Section}:{nameof(BingoOptions.CardsFile)}");
    }

    return shop;
});

builder.Services.AddSingleton(provider =>
{
    provider.GetRequiredService<ILogger<ItemDrops>>().LogInformation(
        "Item boxes and bonuses give {Count} items, from {Source}",
        itemDrops.Items.Count, itemDropsFound ?? $"{MatchOptions.Section}:{nameof(MatchOptions.ItemBoxItemIds)}");
    return itemDrops;
});

builder.Services
    .AddOptions<PlayTimeOptions>()
    .Bind(builder.Configuration.GetSection(PlayTimeOptions.Section))
    .Validate(
        o => o.AllowedSeconds is null or > 0,
        "PlayTime:AllowedSeconds must be above zero, or left out for no limit: " +
        "with no time allowed, the client quits at every lobby")
    .ValidateOnStart();

builder.Services.AddPostgresStorage();
builder.Services.AddSingleton<PasswordHasher>();
builder.Services.AddSingleton<AccountHandlers>();
builder.Services.AddSingleton<CharacterHandlers>();
builder.Services.AddSingleton<UserInfoHandlers>();
builder.Services.AddSingleton<FriendSystem>();
builder.Services.AddSingleton<FriendHandlers>();
builder.Services.AddSingleton<MessengerRoutes>();
builder.Services.AddSingleton<GuildSystem>();
builder.Services.AddSingleton<GuildHandlers>();
builder.Services.AddSingleton<RankingHandlers>();
builder.Services.AddSingleton<SoulMateSystem>();
builder.Services.AddSingleton<ChannelHandlers>();
builder.Services.AddSingleton<LobbyHandlers>();
builder.Services.AddSingleton<MailSystem>();
builder.Services.AddSingleton<LobbyRoster>();
builder.Services.AddSingleton<RoomDirectory>();

// Started before the listener, so that it stops after it: a server stopping waits for
// every match's payment under way.
builder.Services.AddSingleton<MatchPayouts>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<MatchPayouts>());
builder.Services.AddHostedService<RankingUpdates>();
builder.Services.AddSingleton<RoomHandlers>();
builder.Services.AddSingleton<MatchHandlers>();
builder.Services.AddSingleton<ChatHandlers>();
builder.Services.AddSingleton<InventoryHandlers>();
builder.Services.AddSingleton<ItemAbilities>();
builder.Services.AddSingleton<ShopHandlers>();
builder.Services.AddSingleton<BingoHandlers>();
builder.Services.AddSingleton<QuestNews>();
builder.Services.AddSingleton<QuestHandlers>();
builder.Services.AddSingleton(Random.Shared);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ClientClock>();
builder.Services.AddSingleton<PlayTimeGrant>();
builder.Services.AddSingleton<PacketDispatcher>();
builder.Services.AddSingleton<MessengerDispatcher>();
builder.Services.AddSingleton<LoggedInAccounts>();

builder.Services.AddSingleton(provider =>
{
    var channels = provider.GetRequiredService<IOptions<ChannelOptions>>().Value;
    var server = provider.GetRequiredService<IOptions<GameServerOptions>>().Value;
    var address = AdvertisedAddress.Choose(
        channels.Server.PublicAddress,
        server.BindAddress,
        (ushort)(channels.Server.PublicPort ?? server.Port),
        AdvertisedAddress.DetectOutbound);

    // Said once, with how it was chosen: a worked-out address is the one most likely to be
    // unreachable from outside, and nothing else would show it.
    provider.GetRequiredService<ILogger<ChannelDirectory>>().LogInformation(
        "Clients are told the channels are at {Address}:{Port} ({Source})", address.Address, address.Port, address.Source);
    return new ChannelDirectory(channels, address);
});

builder.Services.AddSingleton(provider => PacketNames.Load(
    provider.GetRequiredService<IOptions<GameServerOptions>>().Value.PacketNamesFile,
    builder.Environment.ContentRootPath,
    provider.GetRequiredService<ILogger<PacketNames>>()));

builder.Services.AddSingleton<HandshakeKeySource>(_ =>
{
    // The default generator is safe to share between threads.
    var random = RandomNumberGenerator.Create();
    return () => HandshakeKeys.Generate(random);
});

builder.Services.AddSingleton(provider => new SessionServices(
    provider.GetRequiredService<PacketDispatcher>(),
    provider.GetRequiredService<PacketNames>(),
    provider.GetRequiredService<IOptions<GameServerOptions>>().Value,
    provider.GetRequiredService<HandshakeKeySource>(),
    provider.GetRequiredService<LoggedInAccounts>(),
    provider.GetRequiredService<ChannelDirectory>(),
    provider.GetRequiredService<LobbyRoster>(),
    provider.GetRequiredService<RoomDirectory>(),
    provider.GetRequiredService<FriendSystem>(),
    provider.GetRequiredService<FriendHandlers>(),
    provider.GetRequiredService<MessengerRoutes>(),
    provider.GetRequiredService<MessengerDispatcher>(),
    provider.GetRequiredService<GuildSystem>(),
    provider.GetRequiredService<SoulMateSystem>(),
    provider.GetRequiredService<MailSystem>(),
    provider.GetRequiredService<ILogger<ClientSession>>()));

builder.Services.AddHostedService<GameListener>();

builder.Build().Run();
return 0;
