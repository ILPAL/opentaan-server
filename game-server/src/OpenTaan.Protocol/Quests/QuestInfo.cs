namespace OpenTaan.Protocol.Quests;

/// <summary>All the client shows of a quest. It has no quest table of its own.</summary>
/// <remarks>
/// The client sorts quests by <see cref="SortGroup"/>, then by <see cref="Order"/>.
/// A quest is done once all its objectives are done. It stays in the list until its reward is claimed.
/// </remarks>
/// <param name="QuestId">Never use 10. The client takes that quest's description for a format string.</param>
/// <param name="Title">The quest's name.</param>
/// <param name="SortGroup">Which quests it is listed with, the lowest group first. See <see cref="DailySortGroup"/>. In group 2 the client hides the button to drop the quest.</param>
/// <param name="IsEvent">Whether the client labels it an event quest.</param>
/// <param name="Description">What the player is asked to do.</param>
/// <param name="Order">Its place in its group.</param>
/// <param name="Field1C">Meaning not established yet. The reference sessions carry 0.</param>
/// <param name="Field20">Meaning not established yet. The reference sessions carry 0.</param>
/// <param name="Rewards">The rewards that do not depend on the player's choice.</param>
/// <param name="Choices">The rewards the player picks one of, if any.</param>
/// <param name="Objectives">What counts towards the quest, listed by <see cref="QuestObjective.Step"/>.</param>
/// <param name="CurrentStep">Which step is under way.</param>
[WireClass("QuestInfo")]
public sealed record QuestInfo(
    uint QuestId,
    string Title,
    byte SortGroup,
    bool IsEvent,
    string Description,
    ushort Order,
    uint Field1C,
    byte Field20,
    IReadOnlyList<QuestReward> Rewards,
    IReadOnlyList<QuestReward> Choices,
    IReadOnlyList<QuestObjective> Objectives,
    byte CurrentStep)
{
    /// <summary>
    /// The client labels quests in this group as today's and shows their rewards doubled
    /// to a character wearing a necklace.
    /// </summary>
    public const byte DailySortGroup = 1;

    /// <summary>The fewest bytes one occupies, with both strings and all three lists empty.</summary>
    internal const int MinimumSize = (3 * sizeof(uint)) + (2 * sizeof(byte)) + sizeof(uint) + sizeof(ushort)
        + sizeof(uint) + sizeof(byte) + (3 * sizeof(uint)) + sizeof(byte);

    /// <summary>The id that leads it, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<QuestInfo>.RegistryId;

    internal static QuestInfo ReadFrom(ref PacketReader reader)
    {
        reader.ExpectRegistryId(RegistryId);
        return new QuestInfo(
            reader.ReadUInt32(),
            reader.ReadUtf16String(),
            reader.ReadByte(),
            reader.ReadBoolean(),
            reader.ReadUtf16String(),
            reader.ReadUInt16(),
            reader.ReadUInt32(),
            reader.ReadByte(),
            reader.ReadList(QuestReward.Size, QuestReward.ReadFrom),
            reader.ReadList(QuestReward.Size, QuestReward.ReadFrom),
            reader.ReadList(QuestObjective.MinimumSize, QuestObjective.ReadFrom),
            reader.ReadByte());
    }

    internal void WriteTo(PacketWriter writer)
    {
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32(QuestId);
        writer.WriteUtf16String(Title);
        writer.WriteByte(SortGroup);
        writer.WriteBoolean(IsEvent);
        writer.WriteUtf16String(Description);
        writer.WriteUInt16(Order);
        writer.WriteUInt32(Field1C);
        writer.WriteByte(Field20);
        writer.WriteList(Rewards, static (list, reward) => reward.WriteTo(list));
        writer.WriteList(Choices, static (list, choice) => choice.WriteTo(list));
        writer.WriteList(Objectives, static (list, objective) => objective.WriteTo(list));
        writer.WriteByte(CurrentStep);
    }
}
