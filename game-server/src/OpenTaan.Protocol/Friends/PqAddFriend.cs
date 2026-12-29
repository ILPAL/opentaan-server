using System.Buffers;

namespace OpenTaan.Protocol.Friends;

/// <summary>Asks to add a friend by character name.</summary>
[WireClass("PqAddFriend")]
public sealed record PqAddFriend(string FriendName) : IPacket
{
    public static uint RegistryId => WireIdentity<PqAddFriend>.RegistryId;

    public static PacketReadResult<PqAddFriend> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var friendName = reader.ReadUtf16String();
        return reader.Finish(new PqAddFriend(friendName));
    }

    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUtf16String(FriendName);
    }
}
