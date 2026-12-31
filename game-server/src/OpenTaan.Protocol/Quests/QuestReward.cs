using OpenTaan.Protocol.Accounts;

namespace OpenTaan.Protocol.Quests;

/// <summary>One reward of a quest, written inline without an id of its own.</summary>
/// <param name="Kind">What it gives.</param>
/// <param name="ItemIdOrAmount">The item or the amount. The client crashes on an item its table lacks.</param>
/// <param name="Quantity">How many of the item it gives.</param>
/// <param name="Expires">When the item expires, or <see cref="GameDateTime.Never"/>.</param>
/// <param name="Gender">Who can receive it. <see cref="Gender.Unspecified"/> means everyone.</param>
public readonly record struct QuestReward(QuestRewardKind Kind, uint ItemIdOrAmount, ushort Quantity, GameDateTime Expires, Gender Gender)
{
    /// <summary>Bytes one occupies.</summary>
    internal const int Size = sizeof(byte) + sizeof(uint) + sizeof(ushort) + sizeof(uint) + sizeof(byte);

    internal static QuestReward ReadFrom(ref PacketReader reader)
    {
        var reward = ReadChoice(ref reader);
        if (reward is null)
        {
            reader.Fail(PacketError.UnexpectedValue);
        }

        return reward.GetValueOrDefault();
    }

    // Only the answer to a claim can carry an empty entry, and every byte of it must be zero.
    internal static QuestReward? ReadChoice(ref PacketReader reader)
    {
        var reward = new QuestReward(
            (QuestRewardKind)reader.ReadByte(),
            reader.ReadUInt32(),
            reader.ReadUInt16(),
            GameDateTime.ReadFrom(ref reader),
            (Gender)reader.ReadByte());
        if (reward == default)
        {
            return null;
        }

        if (!Enum.IsDefined(reward.Kind) || !Enum.IsDefined(reward.Gender))
        {
            reader.Fail(PacketError.UnexpectedValue);
        }

        return reward;
    }

    internal void WriteTo(PacketWriter writer)
    {
        writer.WriteByte((byte)Kind);
        writer.WriteUInt32(ItemIdOrAmount);
        writer.WriteUInt16(Quantity);
        Expires.WriteTo(writer);
        writer.WriteByte((byte)Gender);
    }
}
