using System.Buffers;

namespace OpenTaan.Protocol.Friends;

/// <summary>Starts the friend list sync, before <see cref="PcFriendList"/>.</summary>
[WireClass("PcFriendFirst")]
public sealed record PcFriendFirst : IPacket
{
    public static uint RegistryId => WireIdentity<PcFriendFirst>.RegistryId;

    public static PacketReadResult<PcFriendFirst> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        return reader.Finish(new PcFriendFirst());
    }

    public void Write(IBufferWriter<byte> destination) => new PacketWriter(destination).WriteUInt32(RegistryId);
}
