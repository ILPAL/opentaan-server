using System.Buffers;

namespace OpenTaan.Protocol.Friends;

/// <summary>The current character's friend list.</summary>
[WireClass("PcFriendList")]
public sealed record PcFriendList(IReadOnlyList<FriendInfo> Friends) : IPacket
{
    public static uint RegistryId => WireIdentity<PcFriendList>.RegistryId;

    public IReadOnlyList<FriendInfo> Friends { get; } = Friends ?? throw new ArgumentNullException(nameof(Friends));

    public static PacketReadResult<PcFriendList> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var friends = reader.ReadList(FriendInfo.MinimumSize, FriendInfo.ReadFrom);
        return reader.Finish(new PcFriendList(friends));
    }

    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteList(Friends, static (list, friend) => friend.WriteTo(list));
    }
}
