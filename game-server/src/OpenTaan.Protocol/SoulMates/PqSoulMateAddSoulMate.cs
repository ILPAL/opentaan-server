using System.Buffers;

namespace OpenTaan.Protocol.SoulMates;

/// <summary>Asks the server to invite a soul mate by character name.</summary>
[WireClass("PqSoulMate_AddSoulMate")]
public sealed record PqSoulMateAddSoulMate(string TargetName) : IPacket
{
    public static uint RegistryId => WireIdentity<PqSoulMateAddSoulMate>.RegistryId;

    public static PacketReadResult<PqSoulMateAddSoulMate> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var targetName = reader.ReadUtf16String();
        return reader.Finish(new PqSoulMateAddSoulMate(targetName));
    }

    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUtf16String(TargetName);
    }
}
