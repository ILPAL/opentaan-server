using System.Buffers;

namespace OpenTaan.Protocol.Agents;

/// <summary>Asks to see a character: how it looks, its level and its record.</summary>
/// <remarks>
/// The client sends it on its messenger, from the menus of its player lists, and sends no
/// other until <see cref="PrUserInfo"/> arrives. Nothing else ends that wait, so every
/// request needs exactly one answer.
/// </remarks>
/// <param name="CharacterId">The character to show.</param>
[WireClass("PqUserInfo")]
public sealed record PqUserInfo(uint CharacterId) : IPacket
{
    public static uint RegistryId => WireIdentity<PqUserInfo>.RegistryId;

    public static PacketReadResult<PqUserInfo> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var characterId = reader.ReadUInt32();
        return reader.Finish(new PqUserInfo(characterId));
    }

    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32(CharacterId);
    }
}
