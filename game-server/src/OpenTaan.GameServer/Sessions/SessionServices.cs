using OpenTaan.GameServer.Channels;
using OpenTaan.GameServer.Chat;
using OpenTaan.GameServer.Friends;
using OpenTaan.GameServer.Guilds;
using OpenTaan.GameServer.Lobby;
using OpenTaan.GameServer.Mail;
using OpenTaan.GameServer.Messenger;
using OpenTaan.GameServer.Rooms;
using OpenTaan.GameServer.SoulMates;
using OpenTaan.Transport;

namespace OpenTaan.GameServer.Sessions;

/// <summary>Draws the handshake values for a new connection.</summary>
public delegate HandshakeKeys HandshakeKeySource();

/// <summary>What every <see cref="ClientSession"/> shares.</summary>
/// <param name="Dispatcher">Routes each packet to its handler.</param>
/// <param name="Names">Names packets for logs.</param>
/// <param name="Options">Timeouts and limits.</param>
/// <param name="HandshakeKeys">
/// Where handshake values come from: a cryptographic generator in the server, the
/// recorded values when a test replays a session.
/// </param>
/// <param name="LoggedIn">Which connection each logged-in account is live on.</param>
/// <param name="Channels">The channels, and which one each connection is in.</param>
/// <param name="Lobbies">Who is in each channel's lobby.</param>
/// <param name="Rooms">Every room, and who is in each.</param>
/// <param name="Friends">The online characters and the friend lists open on their clients.</param>
/// <param name="FriendActions">Requests received over the messenger connection.</param>
/// <param name="Messenger">The messenger routes offered to live game clients.</param>
/// <param name="MessengerDispatcher">Routes each packet a messenger connection receives to its handler.</param>
/// <param name="Guilds">The guilds shown to live characters' clients.</param>
/// <param name="SoulMates">The soulmate panels and actions for live characters.</param>
/// <param name="Mail">Mailbox synchronization on the game connection.</param>
/// <param name="Logger">The sessions' logger.</param>
public sealed record SessionServices(
    PacketDispatcher Dispatcher,
    PacketNames Names,
    GameServerOptions Options,
    HandshakeKeySource HandshakeKeys,
    LoggedInAccounts LoggedIn,
    ChannelDirectory Channels,
    LobbyRoster Lobbies,
    RoomDirectory Rooms,
    FriendSystem Friends,
    FriendHandlers FriendActions,
    MessengerRoutes Messenger,
    MessengerDispatcher MessengerDispatcher,
    GuildSystem Guilds,
    SoulMateSystem SoulMates,
    MailSystem Mail,
    ILogger<ClientSession> Logger);
