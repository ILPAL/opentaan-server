using System.Buffers;

namespace OpenTaan.Protocol.Friends;

/// <summary>Tells a client the outcome of a friend request, with the other character's entry.</summary>
[WireClass("PrAddFriend")]
public sealed record PrAddFriend(AddFriendResult Result, FriendInfo Friend) : IPacket
{
    public static uint RegistryId => WireIdentity<PrAddFriend>.RegistryId;

    public FriendInfo Friend { get; } = Friend ?? throw new ArgumentNullException(nameof(Friend));

    public static PacketReadResult<PrAddFriend> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var result = (AddFriendResult)reader.ReadByte();
        var friend = FriendInfo.ReadFrom(ref reader);
        return reader.Finish(new PrAddFriend(result, friend));
    }

    public void Write(IBufferWriter<byte> destination)
    {
        DialogStatus.EnsureKnown(Result);

        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte((byte)Result);
        Friend.WriteTo(writer);
    }
}
