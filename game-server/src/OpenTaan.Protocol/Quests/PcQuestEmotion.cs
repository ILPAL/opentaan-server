using System.Buffers;

namespace OpenTaan.Protocol.Quests;

/// <summary>The client reports that enough players in the waiting room showed the same emotion.</summary>
/// <remarks>The client sends this at most once every three minutes.</remarks>
/// <param name="CharacterSlot">The account's place in the login, whose character this is.</param>
/// <param name="QuestId">The quest's <see cref="QuestInfo.QuestId"/>.</param>
/// <param name="RoomSlot">The room slot of the player whose line completed the count.</param>
/// <param name="EmotionId">The emotion they showed.</param>
[WireClass("PcQuestEmotion")]
public sealed record PcQuestEmotion(byte CharacterSlot, uint QuestId, byte RoomSlot, QuestEmotion EmotionId) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PcQuestEmotion>.RegistryId;

    /// <summary>Reads a body the client sent.</summary>
    public static PacketReadResult<PcQuestEmotion> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var characterSlot = reader.ReadByte();
        var questId = reader.ReadUInt32();
        var roomSlot = reader.ReadByte();
        var emotionId = (QuestEmotion)reader.ReadUInt32();
        return reader.Finish(new PcQuestEmotion(characterSlot, questId, roomSlot, emotionId));
    }

    /// <summary>Writes the body, as the client would.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(CharacterSlot);
        writer.WriteUInt32(QuestId);
        writer.WriteByte(RoomSlot);
        writer.WriteUInt32((uint)EmotionId);
    }
}
