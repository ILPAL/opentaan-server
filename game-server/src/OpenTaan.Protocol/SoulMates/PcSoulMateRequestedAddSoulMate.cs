using System.Buffers;

namespace OpenTaan.Protocol.SoulMates;

/// <summary>Asks the recipient to accept or decline a soul mate invitation.</summary>
[WireClass("PcSoulMate_RequestedAddSoulMate")]
public sealed record PcSoulMateRequestedAddSoulMate(uint RequesterId, string RequesterName) : IPacket
{
    public static uint RegistryId => WireIdentity<PcSoulMateRequestedAddSoulMate>.RegistryId;

    public static PacketReadResult<PcSoulMateRequestedAddSoulMate> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var requesterId = reader.ReadUInt32();
        var requesterName = reader.ReadUtf16String();
        return reader.Finish(new PcSoulMateRequestedAddSoulMate(requesterId, requesterName));
    }

    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32(RequesterId);
        writer.WriteUtf16String(RequesterName);
    }
}
