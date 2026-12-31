using OpenTaan.GameServer.Accounts;
using OpenTaan.GameServer.Bingo;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Friends;
using OpenTaan.GameServer.Guilds;
using OpenTaan.GameServer.Inventories;
using OpenTaan.GameServer.Mail;
using OpenTaan.GameServer.Quests;
using OpenTaan.GameServer.Rankings;
using OpenTaan.GameServer.Shop;
using OpenTaan.GameServer.SoulMates;

namespace OpenTaan.GameServer.Storage;

/// <summary>Registers the stores the server keeps in PostgreSQL.</summary>
public static class StorageServices
{
    /// <summary>
    /// Keeps accounts, characters, their items, bingo cards, quests, purchases, relationships, guilds and ranking in the PostgreSQL database <c>ConnectionStrings:Game</c>
    /// names, and adds the check that stops the server on a schema too old for it. Call it
    /// before the listener is added, so the check runs first.
    /// </summary>
    public static IServiceCollection AddPostgresStorage(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton(provider => GameDatabase.Open(provider.GetRequiredService<IConfiguration>()));
        services.AddSingleton<IAccountStore, PostgresAccountStore>();
        services.AddSingleton<PostgresCharacterStore>();
        services.AddSingleton<ICharacterStore>(provider => provider.GetRequiredService<PostgresCharacterStore>());
        services.AddSingleton<IMailStore>(provider => provider.GetRequiredService<PostgresCharacterStore>());
        services.AddSingleton<IInventoryStore>(provider => provider.GetRequiredService<PostgresCharacterStore>());
        services.AddSingleton<IShopStore>(provider => provider.GetRequiredService<PostgresCharacterStore>());
        services.AddSingleton<IBingoStore>(provider => provider.GetRequiredService<PostgresCharacterStore>());
        services.AddSingleton<IQuestStore>(provider => provider.GetRequiredService<PostgresCharacterStore>());
        services.AddSingleton<IFriendStore, PostgresFriendStore>();
        services.AddSingleton<ISoulMateStore, PostgresSoulMateStore>();
        services.AddSingleton<IGuildStore, PostgresGuildStore>();
        services.AddSingleton<IRankingStore, PostgresRankingStore>();
        services.AddHostedService<SchemaCheck>();
        return services;
    }
}
