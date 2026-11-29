using System.Net;
using System.Security.Cryptography;
using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol.Accounts;
using OpenTaan.Protocol.Agents;

namespace OpenTaan.GameServer.Messenger;

/// <summary>The messenger endpoints offered to live game connections and the sockets bound to them.</summary>
public sealed class MessengerRoutes
{
    private readonly Lock _lock = new();
    private readonly Dictionary<uint, Advertisement> _advertised = [];
    private ConnectionAddress? _endpoint;

    internal void Open(ConnectionAddress endpoint)
    {
        lock (_lock)
        {
            _endpoint = endpoint;
        }
    }

    internal void StopAdvertising()
    {
        lock (_lock)
        {
            _endpoint = null;
        }
    }

    // The stock agent echoes the local player ID from the game login. Keep its random
    // value in a positive range and use the account's public ID when telling other players.
    internal uint PlayerIdFor(uint publicPlayerId)
    {
        lock (_lock)
        {
            return _endpoint is not null ? (uint)RandomNumberGenerator.GetInt32(0x40000000, int.MaxValue) : publicPlayerId;
        }
    }

    internal PcGameAgentList? Advertise(ClientSession primary)
    {
        lock (_lock)
        {
            if (_endpoint is not { } endpoint || primary.IsClosing || primary.RemoteEndPoint is not IPEndPoint peer)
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
            return _endpoint is not null && _advertised.Values.Any(offer => offer.Peer.Equals(peer));
        }
    }

    internal ClientSession? TryBind(PqLoginAgent login, IPAddress peer, MessengerConnection connection)
    {
        lock (_lock)
        {
            if (_endpoint is null || !_advertised.TryGetValue(login.AccountId, out var offer) || offer.Child is not null
                || offer.Session.IsClosing || offer.CharacterId != login.CharacterId || offer.Session.PlayerId != login.PlayerId
                || !offer.Peer.Equals(peer))
            {
                return null;
            }

            offer.Child = connection;
            return offer.Session;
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

    private sealed record Advertisement(ClientSession Session, uint CharacterId, IPAddress Peer)
    {
        public MessengerConnection? Child { get; set; }
    }
}
