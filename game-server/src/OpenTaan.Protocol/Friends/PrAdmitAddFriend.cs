using System.Buffers;

namespace OpenTaan.Protocol.Friends;

/// <summary>The recipient's answer to the server's <see cref="PqAdmitAddFriend"/> prompt.</summary>
[WireClass("PrAdmitAddFriend")]
public sealed record PrAdmitAddFriend(bool Accept, uint CharacterId, string CharacterName) : IPacket
{
    public static uint RegistryId => WireIdentity<PrAdmitAddFriend>.RegistryId;

    public static PacketReadResult<PrAdmitAddFriend> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var accept = reader.ReadBoolean();
        var characterId = reader.ReadUInt32();
        var characterName = reader.ReadUtf16String();
        return reader.Finish(new PrAdmitAddFriend(accept, characterId, characterName));
    }

    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteBoolean(Accept);
        writer.WriteUInt32(CharacterId);
        writer.WriteUtf16String(CharacterName);
    }
}
