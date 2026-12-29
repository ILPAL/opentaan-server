using System.Buffers;

namespace OpenTaan.Protocol.Friends;

/// <summary>Asks to show the player as offline to its friends, or to show it as it is again.</summary>
[WireClass("PqMyStateChange")]
public sealed record PqMyStateChange(bool Hide) : IPacket
{
    public static uint RegistryId => WireIdentity<PqMyStateChange>.RegistryId;

    public static PacketReadResult<PqMyStateChange> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var hide = reader.ReadBoolean();
        return reader.Finish(new PqMyStateChange(hide));
    }

    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteBoolean(Hide);
    }
}
