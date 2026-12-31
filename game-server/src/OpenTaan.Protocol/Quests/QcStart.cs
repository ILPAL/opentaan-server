using System.Buffers;

namespace OpenTaan.Protocol.Quests;

/// <summary>Gives a character a new quest.</summary>
/// <param name="CharacterSlot">The account's place in the login, whose character this is.</param>
/// <param name="QuestId">The quest's <see cref="QuestInfo.QuestId"/>.</param>
/// <param name="Quest">The quest to add to the list.</param>
[WireClass("QcStart")]
public sealed record QcStart(byte CharacterSlot, uint QuestId, QuestInfo Quest) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<QcStart>.RegistryId;

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    public static PacketReadResult<QcStart> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var characterSlot = reader.ReadByte();
        var questId = reader.ReadUInt32();
        var quest = QuestInfo.ReadFrom(ref reader);
        return reader.Finish(new QcStart(characterSlot, questId, quest));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(CharacterSlot);
        writer.WriteUInt32(QuestId);
        Quest.WriteTo(writer);
    }
}
