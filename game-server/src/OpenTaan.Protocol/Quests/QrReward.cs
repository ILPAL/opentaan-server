using System.Buffers;

namespace OpenTaan.Protocol.Quests;

/// <summary>The answer to a <see cref="QqReward"/>.</summary>
/// <param name="CharacterSlot">The account's place in the login, whose character this is.</param>
/// <param name="QuestId">The quest's <see cref="QuestInfo.QuestId"/>.</param>
/// <param name="Status">How the claim went.</param>
/// <param name="Choice">The reward the player picked, or null for none.</param>
[WireClass("QrReward")]
public sealed record QrReward(byte CharacterSlot, uint QuestId, QuestRewardStatus Status, QuestReward? Choice) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<QrReward>.RegistryId;

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    public static PacketReadResult<QrReward> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var characterSlot = reader.ReadByte();
        var questId = reader.ReadUInt32();
        var status = (QuestRewardStatus)reader.ReadByte();
        if (!Enum.IsDefined(status))
        {
            reader.Fail(PacketError.UnexpectedValue);
        }

        var choice = QuestReward.ReadChoice(ref reader);
        return reader.Finish(new QrReward(characterSlot, questId, status, choice));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(CharacterSlot);
        writer.WriteUInt32(QuestId);
        writer.WriteByte((byte)Status);
        Choice.GetValueOrDefault().WriteTo(writer);
    }
}
