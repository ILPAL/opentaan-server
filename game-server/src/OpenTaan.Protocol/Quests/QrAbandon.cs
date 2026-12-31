using System.Buffers;

namespace OpenTaan.Protocol.Quests;

/// <summary>The answer to a <see cref="QqAbandon"/>.</summary>
/// <param name="CharacterSlot">The account's place in the login, whose character this is.</param>
/// <param name="QuestId">The quest's <see cref="QuestInfo.QuestId"/>.</param>
/// <param name="Status">Whether the quest was dropped.</param>
[WireClass("QrAbandon")]
public sealed record QrAbandon(byte CharacterSlot, uint QuestId, QuestAbandonStatus Status) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<QrAbandon>.RegistryId;

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    public static PacketReadResult<QrAbandon> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var characterSlot = reader.ReadByte();
        var questId = reader.ReadUInt32();
        var status = (QuestAbandonStatus)reader.ReadByte();
        if (!Enum.IsDefined(status))
        {
            reader.Fail(PacketError.UnexpectedValue);
        }

        return reader.Finish(new QrAbandon(characterSlot, questId, status));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(CharacterSlot);
        writer.WriteUInt32(QuestId);
        writer.WriteByte((byte)Status);
    }
}
