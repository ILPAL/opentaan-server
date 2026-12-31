using System.Buffers;

namespace OpenTaan.Protocol.Quests;

/// <summary>The client reports a match that counts towards a <see cref="QOjtParamFriend"/>.</summary>
/// <remarks>It repeats the objective's own values, so the report does not say who was met.</remarks>
/// <param name="CharacterSlot">The account's place in the login, whose character this is.</param>
/// <param name="QuestId">The quest's <see cref="QuestInfo.QuestId"/>.</param>
/// <param name="Condition">The objective's <see cref="QOjtParamFriend.Condition"/>.</param>
/// <param name="CharacterId">The objective's <see cref="QOjtParamFriend.CharacterId"/>.</param>
[WireClass("PcQuestFriend")]
public sealed record PcQuestFriend(byte CharacterSlot, uint QuestId, PlayWithCondition Condition, uint CharacterId) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PcQuestFriend>.RegistryId;

    /// <summary>Reads a body the client sent.</summary>
    public static PacketReadResult<PcQuestFriend> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var characterSlot = reader.ReadByte();
        var questId = reader.ReadUInt32();
        var condition = QOjtParamFriend.ReadCondition(ref reader);
        var characterId = reader.ReadUInt32();
        return reader.Finish(new PcQuestFriend(characterSlot, questId, condition, characterId));
    }

    /// <summary>Writes the body, as the client would.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(CharacterSlot);
        writer.WriteUInt32(QuestId);
        writer.WriteUInt32((uint)Condition);
        writer.WriteUInt32(CharacterId);
    }
}
