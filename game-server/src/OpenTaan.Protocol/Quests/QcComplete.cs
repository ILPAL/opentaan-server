using System.Buffers;

namespace OpenTaan.Protocol.Quests;

/// <summary>Tells the client a quest's reward is ready to claim.</summary>
/// <param name="CharacterSlot">The account's place in the login, whose character this is.</param>
/// <param name="QuestId">The quest's <see cref="QuestInfo.QuestId"/>.</param>
[WireClass("QcComplete")]
public sealed record QcComplete(byte CharacterSlot, uint QuestId) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<QcComplete>.RegistryId;

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    public static PacketReadResult<QcComplete> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var characterSlot = reader.ReadByte();
        var questId = reader.ReadUInt32();
        return reader.Finish(new QcComplete(characterSlot, questId));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(CharacterSlot);
        writer.WriteUInt32(QuestId);
    }
}
