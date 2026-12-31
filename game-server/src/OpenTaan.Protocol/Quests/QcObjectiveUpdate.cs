using System.Buffers;

namespace OpenTaan.Protocol.Quests;

/// <summary>A character's progress on one objective of a quest.</summary>
/// <param name="CharacterSlot">The account's place in the login, whose character this is.</param>
/// <param name="QuestId">The quest's <see cref="QuestInfo.QuestId"/>.</param>
/// <param name="ObjectiveIndex">Which entry in <see cref="QuestInfo.Objectives"/> to update.</param>
/// <param name="Count">The new <see cref="QuestObjective.Count"/>.</param>
/// <param name="Field20">Replaces <see cref="QuestObjective.Field10"/>.</param>
/// <param name="Field24">The client never reads it.</param>
[WireClass("QcObjectiveUpdate")]
public sealed record QcObjectiveUpdate(byte CharacterSlot, uint QuestId, uint ObjectiveIndex, ushort Count, uint Field20, uint Field24) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<QcObjectiveUpdate>.RegistryId;

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    public static PacketReadResult<QcObjectiveUpdate> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var characterSlot = reader.ReadByte();
        var questId = reader.ReadUInt32();
        var objectiveIndex = reader.ReadUInt32();
        var count = reader.ReadUInt16();
        var field20 = reader.ReadUInt32();
        var field24 = reader.ReadUInt32();
        return reader.Finish(new QcObjectiveUpdate(characterSlot, questId, objectiveIndex, count, field20, field24));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(CharacterSlot);
        writer.WriteUInt32(QuestId);
        writer.WriteUInt32(ObjectiveIndex);
        writer.WriteUInt16(Count);
        writer.WriteUInt32(Field20);
        writer.WriteUInt32(Field24);
    }
}
