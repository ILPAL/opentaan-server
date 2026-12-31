using System.Buffers;

namespace OpenTaan.Protocol.Quests;

/// <summary>The quests a character has and those it has already claimed a reward for.</summary>
/// <param name="CharacterSlot">The account's place in the login, whose character this is.</param>
/// <param name="Quests">The quests the client lists for the character.</param>
/// <param name="CompletedQuestIds">The ids of quests the client marks completed.</param>
[WireClass("PcUpdateQuestList")]
public sealed record PcUpdateQuestList(byte CharacterSlot, IReadOnlyList<QuestInfo> Quests, IReadOnlyList<uint> CompletedQuestIds) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PcUpdateQuestList>.RegistryId;

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    public static PacketReadResult<PcUpdateQuestList> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var characterSlot = reader.ReadByte();
        var quests = reader.ReadList(QuestInfo.MinimumSize, QuestInfo.ReadFrom);
        var completedQuestIds = reader.ReadList(sizeof(uint), static (ref PacketReader element) => element.ReadUInt32());
        return reader.Finish(new PcUpdateQuestList(characterSlot, quests, completedQuestIds));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(CharacterSlot);
        writer.WriteList(Quests, static (list, quest) => quest.WriteTo(list));
        writer.WriteList(CompletedQuestIds, static (list, questId) => list.WriteUInt32(questId));
    }
}
