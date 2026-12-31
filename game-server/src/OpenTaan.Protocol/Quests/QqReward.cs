using System.Buffers;

namespace OpenTaan.Protocol.Quests;

/// <summary>The client claims the reward of a completed quest.</summary>
/// <param name="CharacterSlot">The account's place in the login, whose character this is.</param>
/// <param name="QuestId">The quest's <see cref="QuestInfo.QuestId"/>.</param>
/// <param name="ChoiceIndex">The entry picked from <see cref="QuestInfo.Choices"/>, or null when the list is empty.</param>
[WireClass("QqReward")]
public sealed record QqReward(byte CharacterSlot, uint QuestId, uint? ChoiceIndex) : IPacket
{
    private const uint NoChoice = uint.MaxValue;

    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<QqReward>.RegistryId;

    /// <summary>Reads a body the client sent.</summary>
    public static PacketReadResult<QqReward> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var characterSlot = reader.ReadByte();
        var questId = reader.ReadUInt32();
        var choiceIndex = reader.ReadUInt32();
        return reader.Finish(new QqReward(characterSlot, questId, choiceIndex == NoChoice ? null : choiceIndex));
    }

    /// <summary>Writes the body, as the client would.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(CharacterSlot);
        writer.WriteUInt32(QuestId);
        writer.WriteUInt32(ChoiceIndex ?? NoChoice);
    }
}
