using System.Buffers;
using System.Buffers.Binary;
using System.Net;
using System.Threading.Channels;
using OpenTaan.GameServer.Chat;
using OpenTaan.GameServer.Friends;
using OpenTaan.GameServer.Sessions;
using OpenTaan.GameServer.SoulMates;
using OpenTaan.Protocol;
using OpenTaan.Protocol.Agents;
using OpenTaan.Protocol.Chat;
using OpenTaan.Protocol.Connection;
using OpenTaan.Protocol.Friends;
using OpenTaan.Protocol.SoulMates;
using OpenTaan.Transport;

namespace OpenTaan.GameServer.Messenger;

// Unlike the game connection, the stock messenger sends first and uses plaintext frames.
internal sealed partial class MessengerConnection(
    Stream stream,
    GameServerOptions options,
    MessengerRoutes routes,
    FriendHandlers handlers,
    ChatHandlers chat,
    SoulMateSystem soulMates,
    ILogger logger) : IDisposable
{
    private static readonly TimeSpan Lookahead = TimeSpan.FromMilliseconds(750);
    private static readonly TimeSpan LoginTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan RefusalDelay = TimeSpan.FromMilliseconds(250);

    private readonly CancellationTokenSource _closing = new();
    private readonly Lock _lifetime = new();
    private readonly Channel<IPacket> _outbound = Channel.CreateBounded<IPacket>(new BoundedChannelOptions(options.SendQueueCapacity)
    {
        SingleReader = true,
        FullMode = BoundedChannelFullMode.Wait,
    });

    internal static async Task<bool> TryRunAsync(Stream stream, IPAddress peer, SessionServices services, CancellationToken stopping)
    {
        var header = new byte[TransportLimits.HeaderSize];
        int received;
        using (var probe = CancellationTokenSource.CreateLinkedTokenSource(stopping))
        {
            probe.CancelAfter(Lookahead);
            try
            {
                received = await stream.ReadAsync(header, probe.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!stopping.IsCancellationRequested)
            {
                // A game client waits for the server's greeting. No bytes were taken from it.
                return false;
            }
        }

        if (received != 0)
        {
            using var messenger = new MessengerConnection(stream, services.Options, services.Messenger,
                services.FriendActions, services.Chat, services.SoulMates, services.Logger);
            await messenger.RunAsync(header, received, peer, stopping).ConfigureAwait(false);
        }

        return true;
    }

    internal void Close()
    {
        lock (_lifetime)
        {
            if (_outbound.Writer.TryComplete())
            {
                _closing.Cancel();
            }
        }
    }

    private async Task RunAsync(byte[] header, int received, IPAddress peer, CancellationToken stopping)
    {
        using var connection = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token, stopping);
        var cancellationToken = connection.Token;
        Task writing = Task.CompletedTask;
        PqLoginAgent? login = null;
        ClientSession? primary = null;
        Func<IPacket, bool> send = TrySend;

        try
        {
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                timeout.CancelAfter(LoginTimeout);
                login = await ReadLoginAsync(header, received, timeout.Token, cancellationToken).ConfigureAwait(false);
                if (login is null)
                {
                    LogNoLogin(logger, peer);
                    return;
                }

                // The client ignores the answer and tries again a minute later, so a refusal
                // is seen nowhere but here.
                var binding = routes.Bind(login, peer, this, out primary);
                if (primary is null)
                {
                    LogRefused(logger, peer, login.AccountId, binding);

                    // Keep the connection charged against the listener's per-address limit
                    // for a short time to bound guesses at a live login's private id.
                    await Task.Delay(RefusalDelay, timeout.Token).ConfigureAwait(false);
                }
                else
                {
                    LogAttached(logger, primary.Id, peer);
                }

                await WriteAsync(new PrLoginAgent(primary is null ? (byte)1 : (byte)0, 0), timeout.Token).ConfigureAwait(false);
                if (primary is null)
                {
                    return;
                }
            }

            writing = WriteLoopAsync(cancellationToken);
            await handlers.AttachAsync(primary, login.CharacterId, send, cancellationToken).ConfigureAwait(false);
            await ReadLoopAsync(primary, login.CharacterId, header, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Login/idle deadline, the game connection closing, or host shutdown.
        }
        catch (IOException)
        {
            // EOF, malformed framing, or a failed socket. Only this child is closed.
        }
        finally
        {
            if (primary is not null && login is not null)
            {
                handlers.Detach(primary, login.CharacterId, send);
                routes.Unbind(login.AccountId, this);
            }

            Close();
            await writing.ConfigureAwait(false);
        }
    }

    // Null when the connection sends something else first, closes, or sends nothing before the deadline.
    private async ValueTask<PqLoginAgent?> ReadLoginAsync(
        byte[] header, int received, CancellationToken deadline, CancellationToken connection)
    {
        try
        {
            var body = await ReadBodyAsync(header, received, deadline).ConfigureAwait(false);
            while (RegistryId(body) == PqKeepAlive.RegistryId)
            {
                body = await ReadBodyAsync(header, 0, deadline).ConfigureAwait(false);
            }

            return PqLoginAgent.TryRead(body).Packet;
        }
        catch (IOException)
        {
            return null;
        }
        catch (OperationCanceledException) when (!connection.IsCancellationRequested)
        {
            return null;
        }
    }

    private async Task ReadLoopAsync(ClientSession primary, uint characterId, byte[] header, CancellationToken cancellationToken)
    {
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        while (true)
        {
            idle.CancelAfter(options.IdleTimeout);
            var body = await ReadBodyAsync(header, 0, idle.Token).ConfigureAwait(false);
            idle.CancelAfter(Timeout.InfiniteTimeSpan);
            await DispatchAsync(primary, characterId, body, cancellationToken).ConfigureAwait(false);
        }
    }

    private ValueTask DispatchAsync(ClientSession primary, uint characterId, byte[] body, CancellationToken cancellationToken) =>
        RegistryId(body) switch
        {
            var id when id == PcChatMsg.RegistryId =>
                chat.WhisperAsync(primary, characterId, Read(PcChatMsg.TryRead(body)), Reply),
            var id when id == PqAddFriend.RegistryId =>
                handlers.AddAsync(primary, characterId, Read(PqAddFriend.TryRead(body)), Reply, cancellationToken),
            var id when id == PrAdmitAddFriend.RegistryId =>
                handlers.AdmitAsync(primary, characterId, Read(PrAdmitAddFriend.TryRead(body)), Reply, cancellationToken),
            var id when id == PqDelFriend.RegistryId =>
                handlers.DeleteAsync(primary, characterId, Read(PqDelFriend.TryRead(body)), Reply, cancellationToken),
            var id when id == PqBlockFriend.RegistryId =>
                handlers.BlockAsync(primary, characterId, Read(PqBlockFriend.TryRead(body)), Reply, cancellationToken),
            var id when id == PqMyStateChange.RegistryId =>
                handlers.ChangeStateAsync(primary, characterId, Read(PqMyStateChange.TryRead(body))),
            var id when id == PqSoulMateAddSoulMate.RegistryId =>
                soulMates.InviteAsync(primary, characterId, Read(PqSoulMateAddSoulMate.TryRead(body)), Reply, cancellationToken),
            var id when id == PrSoulMateRequestedAddSoulMate.RegistryId =>
                soulMates.AnswerAsync(primary, characterId, Read(PrSoulMateRequestedAddSoulMate.TryRead(body)), Reply, cancellationToken),
            var id when id == PqSoulMateDelSoulMate.RegistryId =>
                soulMates.DeleteAsync(primary, characterId, Read(PqSoulMateDelSoulMate.TryRead(body)), Reply, cancellationToken),
            // The client also sends its keepalive and copies of game broadcasts here.
            _ => ValueTask.CompletedTask,
        };

    private async ValueTask<byte[]> ReadBodyAsync(byte[] header, int received, CancellationToken cancellationToken)
    {
        await stream.ReadExactlyAsync(header.AsMemory(received), cancellationToken).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadUInt32LittleEndian(header);
        if (length is < sizeof(uint) or > TransportLimits.MaxPlaintextBody)
        {
            throw new IOException("Invalid messenger frame length.");
        }

        var body = new byte[length];
        await stream.ReadExactlyAsync(body, cancellationToken).ConfigureAwait(false);
        return body;
    }

    private static uint RegistryId(byte[] body) => BinaryPrimitives.ReadUInt32LittleEndian(body);

    private static TPacket Read<TPacket>(PacketReadResult<TPacket> result) where TPacket : class =>
        result.Packet ?? throw new IOException($"Invalid messenger packet: {result.Error}.");

    private void Reply(IPacket packet) => TrySend(packet);

    private bool TrySend(IPacket packet)
    {
        if (_outbound.Writer.TryWrite(packet))
        {
            return true;
        }

        Close();
        return false;
    }

    private async Task WriteLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var packet in _outbound.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                await WriteAsync(packet, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (IOException)
        {
            Close();
        }
        catch (OperationCanceledException)
        {
            Close();
        }
    }

    private async ValueTask WriteAsync(IPacket packet, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(options.SendTimeout);
        var body = new ArrayBufferWriter<byte>();
        packet.Write(body);
        var seed = OpenTaanCipher.PlaintextSeed;
        var frame = new byte[FrameWriter.FrameLength(body.WrittenCount, seed)];
        FrameWriter.Write(body.WrittenSpan, seed, frame);
        await stream.WriteAsync(frame, timeout.Token).ConfigureAwait(false);
    }

    public void Dispose()
    {
        Close();
        _closing.Dispose();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Connection {ConnectionId}'s messenger attached from {Peer}")]
    private static partial void LogAttached(ILogger logger, long connectionId, IPAddress peer);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Refused a messenger login from {Peer} for account {AccountId}: {Binding}")]
    private static partial void LogRefused(ILogger logger, IPAddress peer, uint accountId, MessengerBinding binding);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Closed a connection from {Peer} that sent no messenger login")]
    private static partial void LogNoLogin(ILogger logger, IPAddress peer);
}
