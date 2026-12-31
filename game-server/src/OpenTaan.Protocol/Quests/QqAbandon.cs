using System.Buffers;

namespace OpenTaan.Protocol.Quests;

/// <summary>The client asks to drop a quest.</summary>
/// <param name="CharacterSlot">The account's place in the login, whose character this is.</param>
/// <param name="QuestId">The quest's <see cref="QuestInfo.QuestId"/>.</param>
[WireClass("QqAbandon")]
public sealed record QqAbandon(byte CharacterSlot, uint QuestId) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<QqAbandon>.RegistryId;

    /// <summary>Reads a body the client sent.</summary>
    public static PacketReadResult<QqAbandon> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var characterSlot = reader.ReadByte();
        var questId = reader.ReadUInt32();
        return reader.Finish(new QqAbandon(characterSlot, questId));
    }

    /// <summary>Writes the body, as the client would.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(CharacterSlot);
        writer.WriteUInt32(QuestId);
    }
}
