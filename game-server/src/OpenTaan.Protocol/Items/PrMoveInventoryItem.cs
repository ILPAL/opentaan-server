using System.Buffers;

namespace OpenTaan.Protocol.Items;

/// <summary>The answer to <see cref="PqMoveInventoryItem"/>, which lets the client send its next inventory request.</summary>
/// <remarks>
/// The client only plays a sound on it: what it shows comes from the inventories the
/// server sends, never from this answer.
/// </remarks>
/// <param name="FromInventoryTypeId">The inventory the item came from.</param>
/// <param name="ToInventoryTypeId">The inventory it went to.</param>
[WireClass("PrMoveInventoryItem")]
public sealed record PrMoveInventoryItem(uint FromInventoryTypeId, uint ToInventoryTypeId) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PrMoveInventoryItem>.RegistryId;

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    public static PacketReadResult<PrMoveInventoryItem> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var fromInventoryTypeId = reader.ReadUInt32();
        var toInventoryTypeId = reader.ReadUInt32();
        return reader.Finish(new PrMoveInventoryItem(fromInventoryTypeId, toInventoryTypeId));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32(FromInventoryTypeId);
        writer.WriteUInt32(ToInventoryTypeId);
    }
}
