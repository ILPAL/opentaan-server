using System.Buffers;

namespace OpenTaan.Protocol.SoulMates;

/// <summary>Answers a removal request. Both mates receive the same ids on success.</summary>
[WireClass("PcSoulMate_DelSoulMate")]
public sealed record PcSoulMateDelSoulMate(uint InitiatorId, uint TargetId, byte ResultCode) : IPacket
{
    public static uint RegistryId => WireIdentity<PcSoulMateDelSoulMate>.RegistryId;

    public static PacketReadResult<PcSoulMateDelSoulMate> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var initiatorId = reader.ReadUInt32();
        var targetId = reader.ReadUInt32();
        var resultCode = reader.ReadByte();
        return reader.Finish(new PcSoulMateDelSoulMate(initiatorId, targetId, resultCode));
    }

    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32(InitiatorId);
        writer.WriteUInt32(TargetId);
        writer.WriteByte(ResultCode);
    }
}
