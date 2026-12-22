using System.Buffers;

namespace OpenTaan.Protocol.Items;

/// <summary>The answer to <see cref="PqDropInventoryItem"/>, which lets the client send its next inventory request. It carries nothing but its id.</summary>
[WireClass("PrDropInventoryItem")]
public sealed record PrDropInventoryItem : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PrDropInventoryItem>.RegistryId;

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    public static PacketReadResult<PrDropInventoryItem> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        return reader.Finish(new PrDropInventoryItem());
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination) => new PacketWriter(destination).WriteUInt32(RegistryId);
}
