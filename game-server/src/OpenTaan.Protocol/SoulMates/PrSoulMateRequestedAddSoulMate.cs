using System.Buffers;

namespace OpenTaan.Protocol.SoulMates;

/// <summary>Carries the recipient's answer to a soul mate invitation.</summary>
[WireClass("PrSoulMate_RequestedAddSoulMate")]
public sealed record PrSoulMateRequestedAddSoulMate(string RequesterName, uint RequesterId, bool Accept) : IPacket
{
    public static uint RegistryId => WireIdentity<PrSoulMateRequestedAddSoulMate>.RegistryId;

    public static PacketReadResult<PrSoulMateRequestedAddSoulMate> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var requesterName = reader.ReadUtf16String();
        var requesterId = reader.ReadUInt32();
        var accept = reader.ReadBoolean();
        return reader.Finish(new PrSoulMateRequestedAddSoulMate(requesterName, requesterId, accept));
    }

    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUtf16String(RequesterName);
        writer.WriteUInt32(RequesterId);
        writer.WriteBoolean(Accept);
    }
}
