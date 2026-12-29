using System.Buffers;

namespace OpenTaan.Protocol.SoulMates;

/// <summary>Asks to remove a soul mate by character id.</summary>
[WireClass("PqSoulMate_DelSoulMate")]
public sealed record PqSoulMateDelSoulMate(uint TargetMateId) : IPacket
{
    public static uint RegistryId => WireIdentity<PqSoulMateDelSoulMate>.RegistryId;

    public static PacketReadResult<PqSoulMateDelSoulMate> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var targetMateId = reader.ReadUInt32();
        return reader.Finish(new PqSoulMateDelSoulMate(targetMateId));
    }

    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32(TargetMateId);
    }
}
