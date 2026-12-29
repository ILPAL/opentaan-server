using System.Buffers.Binary;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Chat;
using OpenTaan.GameServer.Friends;
using OpenTaan.GameServer.Guilds;
using OpenTaan.GameServer.Rankings;
using OpenTaan.GameServer.Sessions;
using OpenTaan.GameServer.SoulMates;
using OpenTaan.Protocol;
using OpenTaan.Protocol.Agents;
using OpenTaan.Protocol.Chat;
using OpenTaan.Protocol.Connection;
using OpenTaan.Protocol.Friends;
using OpenTaan.Protocol.Guilds;
using OpenTaan.Protocol.Rankings;
using OpenTaan.Protocol.SoulMates;

namespace OpenTaan.GameServer.Messenger;

/// <summary>
/// Acts on a packet that arrived on the messenger bound to <paramref name="primary"/>, for
/// its first selected character, <paramref name="characterId"/>. An answer goes to
/// <paramref name="reply"/>, on that messenger.
/// </summary>
internal delegate ValueTask MessengerHandler<in TPacket>(
    ClientSession primary, uint characterId, TPacket packet, Action<IPacket> reply, CancellationToken cancellationToken);

/// <summary>
/// Sends each packet a messenger connection receives to its handler, by the registry id
/// that leads its body.
/// </summary>
/// <remarks>
/// As on the game connection, the table is the whole policy. Two things differ. The client
/// also sends its keepalive and copies of game broadcasts here, so a packet the table does
/// not name is dropped rather than refused. And a body its codec refuses closes only the
/// messenger, which the client opens again within a minute.
/// </remarks>
public sealed class MessengerDispatcher
{
    private readonly Dictionary<uint, Route> _routes;

    public MessengerDispatcher(
        FriendHandlers friends,
        ChatHandlers chat,
        GuildHandlers guilds,
        SoulMateSystem soulMates,
        UserInfoHandlers userInfo,
        RankingHandlers rankings)
    {
        ArgumentNullException.ThrowIfNull(friends);
        ArgumentNullException.ThrowIfNull(chat);
        ArgumentNullException.ThrowIfNull(guilds);
        ArgumentNullException.ThrowIfNull(soulMates);
        ArgumentNullException.ThrowIfNull(userInfo);
        ArgumentNullException.ThrowIfNull(rankings);

        _routes = new Dictionary<uint, Route>
        {
            [PqKeepAlive.RegistryId] = Route.Ignored,
            [PcChatMsg.RegistryId] = Route.To<PcChatMsg>(PcChatMsg.TryRead,
                (primary, characterId, packet, reply, _) => chat.OnMessengerAsync(primary, characterId, packet, reply)),
            [PqAddFriend.RegistryId] = Route.To<PqAddFriend>(PqAddFriend.TryRead, friends.AddAsync),
            [PrAdmitAddFriend.RegistryId] = Route.To<PrAdmitAddFriend>(PrAdmitAddFriend.TryRead, friends.AdmitAsync),
            [PqDelFriend.RegistryId] = Route.To<PqDelFriend>(PqDelFriend.TryRead, friends.DeleteAsync),
            [PqBlockFriend.RegistryId] = Route.To<PqBlockFriend>(PqBlockFriend.TryRead, friends.BlockAsync),
            [PqMyStateChange.RegistryId] = Route.To<PqMyStateChange>(PqMyStateChange.TryRead,
                (primary, characterId, packet, _, _) => friends.ChangeStateAsync(primary, characterId, packet)),
            [PqMakeGuild.RegistryId] = Route.To<PqMakeGuild>(PqMakeGuild.TryRead,
                (primary, characterId, packet, _, _) => guilds.MakeAsync(primary, characterId, packet)),
            [PqInvitingGuild.RegistryId] = Route.To<PqInvitingGuild>(PqInvitingGuild.TryRead,
                (primary, characterId, packet, _, _) => guilds.InviteAsync(primary, characterId, packet)),
            [PaInvitingGuild.RegistryId] = Route.To<PaInvitingGuild>(PaInvitingGuild.TryRead,
                (primary, characterId, packet, _, _) => guilds.AnswerAsync(primary, characterId, packet)),
            [PqQuitGuild.RegistryId] = Route.To<PqQuitGuild>(PqQuitGuild.TryRead,
                (primary, characterId, packet, _, _) => guilds.QuitAsync(primary, characterId, packet)),
            [PqGuildMemberGrade.RegistryId] = Route.To<PqGuildMemberGrade>(PqGuildMemberGrade.TryRead,
                (primary, characterId, packet, _, _) => guilds.ChangeGradeAsync(primary, characterId, packet)),
            [PqSetGuildMaster.RegistryId] = Route.To<PqSetGuildMaster>(PqSetGuildMaster.TryRead,
                (primary, characterId, packet, _, _) => guilds.HandOverAsync(primary, characterId, packet)),
            [PqSetGuildMessage.RegistryId] = Route.To<PqSetGuildMessage>(PqSetGuildMessage.TryRead,
                (primary, characterId, packet, _, _) => guilds.SetNoticeAsync(primary, characterId, packet)),
            [PqSoulMateAddSoulMate.RegistryId] = Route.To<PqSoulMateAddSoulMate>(PqSoulMateAddSoulMate.TryRead, soulMates.InviteAsync),
            [PrSoulMateRequestedAddSoulMate.RegistryId] = Route.To<PrSoulMateRequestedAddSoulMate>(
                PrSoulMateRequestedAddSoulMate.TryRead, soulMates.AnswerAsync),
            [PqSoulMateDelSoulMate.RegistryId] = Route.To<PqSoulMateDelSoulMate>(PqSoulMateDelSoulMate.TryRead, soulMates.DeleteAsync),
            [PqUserInfo.RegistryId] = Route.To<PqUserInfo>(PqUserInfo.TryRead,
                (primary, _, packet, _, _) => userInfo.ShowAsync(primary, packet)),
            [PqRankingTotal.RegistryId] = Route.To<PqRankingTotal>(PqRankingTotal.TryRead,
                (primary, _, packet, _, _) => rankings.CountPagesAsync(primary, packet)),
            [PqGetUserRank.RegistryId] = Route.To<PqGetUserRank>(PqGetUserRank.TryRead,
                (primary, characterId, _, _, _) => rankings.ShowOwnPlaceAsync(primary, characterId)),
            [PqGetUserRanking.RegistryId] = Route.To<PqGetUserRanking>(PqGetUserRanking.TryRead,
                (primary, _, packet, _, _) => rankings.ShowPageAsync(primary, packet)),
            [PqUserRankingSearch.RegistryId] = Route.To<PqUserRankingSearch>(PqUserRankingSearch.TryRead,
                (primary, _, packet, _, _) => rankings.SearchAsync(primary, packet)),
            [PqRankUserInfo.RegistryId] = Route.To<PqRankUserInfo>(PqRankUserInfo.TryRead,
                (primary, _, packet, _, _) => rankings.ShowCharacterAsync(primary, packet)),
        };
    }

    /// <summary>
    /// Handles one packet body, at least as long as a registry id. Decoding finishes before
    /// this returns its task, so the caller may reuse <paramref name="body"/>'s memory then.
    /// </summary>
    /// <exception cref="IOException">The packet's codec refused <paramref name="body"/>.</exception>
    internal ValueTask DispatchAsync(ClientSession primary, uint characterId, ReadOnlySpan<byte> body,
        Action<IPacket> reply, CancellationToken cancellationToken)
    {
        if (!_routes.TryGetValue(BinaryPrimitives.ReadUInt32LittleEndian(body), out var route))
        {
            return ValueTask.CompletedTask;
        }

        var error = route.TryHandle(primary, characterId, body, reply, cancellationToken, out var handled);
        return error == PacketError.None ? handled : throw new IOException($"Invalid messenger packet: {error}.");
    }

    private abstract class Route
    {
        public static readonly Route Ignored = new IgnoredRoute();

        public static Route To<TPacket>(PacketDecoder<TPacket> decode, MessengerHandler<TPacket> handle)
            where TPacket : class => new HandledRoute<TPacket>(decode, handle);

        public abstract PacketError TryHandle(ClientSession primary, uint characterId, ReadOnlySpan<byte> body,
            Action<IPacket> reply, CancellationToken cancellationToken, out ValueTask handled);
    }

    private sealed class IgnoredRoute : Route
    {
        public override PacketError TryHandle(ClientSession primary, uint characterId, ReadOnlySpan<byte> body,
            Action<IPacket> reply, CancellationToken cancellationToken, out ValueTask handled)
        {
            handled = ValueTask.CompletedTask;
            return PacketError.None;
        }
    }

    private sealed class HandledRoute<TPacket>(PacketDecoder<TPacket> decode, MessengerHandler<TPacket> handle) : Route
        where TPacket : class
    {
        public override PacketError TryHandle(ClientSession primary, uint characterId, ReadOnlySpan<byte> body,
            Action<IPacket> reply, CancellationToken cancellationToken, out ValueTask handled)
        {
            var read = decode(body);
            handled = read.Succeeded ? handle(primary, characterId, read.Packet, reply, cancellationToken) : ValueTask.CompletedTask;
            return read.Error;
        }
    }
}
