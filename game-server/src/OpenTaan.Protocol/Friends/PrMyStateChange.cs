using System.Buffers;

namespace OpenTaan.Protocol.Friends;

/// <summary>
/// Tells the client whether its player is shown as offline to its friends. The client
/// takes it whenever it comes, asked for or not, and shows its state button by it.
/// </summary>
[WireClass("PrMyStateChange")]
public sealed record PrMyStateChange(bool Hidden) : IPacket
{
    public static uint RegistryId => WireIdentity<PrMyStateChange>.RegistryId;

    public static PacketReadResult<PrMyStateChange> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var hidden = reader.ReadBoolean();
        return reader.Finish(new PrMyStateChange(hidden));
    }

    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteBoolean(Hidden);
    }
}
