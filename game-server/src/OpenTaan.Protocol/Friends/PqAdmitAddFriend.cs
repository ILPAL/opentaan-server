using System.Buffers;

namespace OpenTaan.Protocol.Friends;

/// <summary>The server's prompt for the recipient to accept or reject a friend request.</summary>
[WireClass("PqAdmitAddFriend")]
public sealed record PqAdmitAddFriend(uint CharacterId, string CharacterName) : IPacket
{
    public static uint RegistryId => WireIdentity<PqAdmitAddFriend>.RegistryId;

    public static PacketReadResult<PqAdmitAddFriend> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var characterId = reader.ReadUInt32();
        var characterName = reader.ReadUtf16String();
        return reader.Finish(new PqAdmitAddFriend(characterId, characterName));
    }

    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32(CharacterId);
        writer.WriteUtf16String(CharacterName);
    }
}
