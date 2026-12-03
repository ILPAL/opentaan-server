using System.Net;
using System.Security.Cryptography;
using OpenTaan.GameServer.Channels;
using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol.Accounts;
using OpenTaan.Protocol.Agents;

namespace OpenTaan.GameServer.Messenger;

/// <summary>The messenger endpoints offered to live game connections and the sockets bound to them.</summary>
public sealed class MessengerRoutes
{
    private readonly Lock _lock = new();
    private readonly Dictionary<uint, Advertisement> _advertised = [];
    private Endpoints? _endpoints;

    /// <summary>
    /// Starts offering the messenger: at <paramref name="configured"/> when an address is
    /// configured, otherwise at the address each game connection arrived at.
    /// </summary>
    internal void Open(ConnectionAddress? configured)
    {
        lock (_lock)
        {
            _endpoints = new Endpoints(configured);
        }
    }

    internal void StopAdvertising()
    {
        lock (_lock)
        {
            _endpoints = null;
        }
    }

    // The stock agent echoes the local player ID from the game login. Keep its random
    // value in a positive range and use the account's public ID when telling other players.
    internal uint PlayerIdFor(uint publicPlayerId)
    {
        lock (_lock)
        {
            return _endpoints is not null ? (uint)RandomNumberGenerator.GetInt32(0x40000000, int.MaxValue) : publicPlayerId;
        }
    }

    internal PcGameAgentList? Advertise(ClientSession primary)
    {
        lock (_lock)
        {
            if (_endpoints?.For(primary) is not { } endpoint || primary.IsClosing || primary.RemoteEndPoint is not IPEndPoint peer)
            {
                return null;
            }

            var accountId = primary.Accounts[0].AccountId;
            if (!_advertised.ContainsKey(accountId))
            {
                _advertised.Add(accountId, new Advertisement(primary, primary.SelectedCharacterIds[0], peer.Address));
            }

            // The client retains its existing socket when it sees the same entry key again.
            return new PcGameAgentList([new GameAgentEntry("messenger", unchecked((uint)primary.Id), endpoint)]);
        }
    }

    internal bool ExpectsFrom(IPAddress peer)
    {
        lock (_lock)
        {
            return _endpoints is not null && _advertised.Values.Any(offer => offer.Peer.Equals(peer));
        }
    }

    /// <summary>
    /// Links a messenger's login to the live game connection it names, or says why it cannot.
    /// </summary>
    /// <param name="login">The first packet the messenger sent.</param>
    /// <param name="peer">The address the messenger came from.</param>
    /// <param name="connection">The messenger, kept as the game connection's while it is linked.</param>
    /// <param name="primary">The game connection, when linked; otherwise null.</param>
    internal MessengerBinding Bind(PqLoginAgent login, IPAddress peer, MessengerConnection connection, out ClientSession? primary)
    {
        primary = null;
        lock (_lock)
        {
            if (_endpoints is null)
            {
                return MessengerBinding.Closed;
            }

            if (!_advertised.TryGetValue(login.AccountId, out var offer) || offer.Session.IsClosing)
            {
                return MessengerBinding.NoGameConnection;
            }

            if (offer.Child is not null)
            {
                return MessengerBinding.AlreadyAttached;
            }

            if (offer.CharacterId != login.CharacterId)
            {
                return MessengerBinding.OtherCharacter;
            }

            if (offer.Session.PlayerId != login.PlayerId)
            {
                return MessengerBinding.WrongPlayerId;
            }

            if (!offer.Peer.Equals(peer))
            {
                return MessengerBinding.OtherAddress;
            }

            offer.Child = connection;
            primary = offer.Session;
            return MessengerBinding.Bound;
        }
    }

    internal void Unbind(uint accountId, MessengerConnection connection)
    {
        lock (_lock)
        {
            if (_advertised.TryGetValue(accountId, out var offer) && offer.Child == connection)
            {
                offer.Child = null;
            }
        }
    }

    internal void Withdraw(ClientSession primary)
    {
        if (!primary.IsLoggedIn)
        {
            return;
        }

        MessengerConnection? child = null;
        lock (_lock)
        {
            var accountId = primary.Accounts[0].AccountId;
            if (_advertised.TryGetValue(accountId, out var offer) && offer.Session == primary)
            {
                _advertised.Remove(accountId);
                child = offer.Child;
            }
        }

        child?.Close();
    }

    // The client opens its messenger wherever it is told, so it must be told an address it
    // can reach. Only the configured one is known to be reachable from behind a router or a
    // container. Without one, the address the client's own game connection arrived at is:
    // over a VPN, on a local network or on this machine alike.
    private sealed record Endpoints(ConnectionAddress? Configured)
    {
        public ConnectionAddress? For(ClientSession primary) =>
            Configured ?? AdvertisedAddress.Reached(primary.LocalEndPoint)?.ToWire();
    }

    private sealed record Advertisement(ClientSession Session, uint CharacterId, IPAddress Peer)
    {
        public MessengerConnection? Child { get; set; }
    }
}
