using System.Buffers;

namespace OpenTaan.Protocol.SoulMates;

/// <summary>Updates a character's own soul point balance.</summary>
[WireClass("PcSoulMate_UpdateSoulPoint")]
public sealed record PcSoulMateUpdateSoulPoint(uint CharacterId, uint SoulPoint) : IPacket
{
    public static uint RegistryId => WireIdentity<PcSoulMateUpdateSoulPoint>.RegistryId;

    public static PacketReadResult<PcSoulMateUpdateSoulPoint> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var characterId = reader.ReadUInt32();
        var soulPoint = reader.ReadUInt32();
        return reader.Finish(new PcSoulMateUpdateSoulPoint(characterId, soulPoint));
    }

    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32(CharacterId);
        writer.WriteUInt32(SoulPoint);
    }
}
