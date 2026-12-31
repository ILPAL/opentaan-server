namespace OpenTaan.Protocol.Quests;

/// <summary>Play a match with someone who meets the given condition.</summary>
/// <remarks><see cref="CharacterId"/> counts only for <see cref="PlayWithCondition.Character"/>.</remarks>
[WireClass("QOjtParamFriend")]
public sealed record QOjtParamFriend(byte Field08, byte Step, ushort Count, ushort Target, uint Field10, PlayWithCondition Condition, uint CharacterId)
    : QuestObjective(Field08, Step, Count, Target, Field10)
{
    /// <summary>The id that leads it, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<QOjtParamFriend>.RegistryId;

    /// <inheritdoc/>
    public override byte Kind => 13;

    /// <inheritdoc/>
    private protected override uint KindRegistryId => RegistryId;

    internal static QOjtParamFriend ReadRest(ref PacketReader reader, in Common common) =>
        new(common.Field08, common.Step, common.Count, common.Target, common.Field10, ReadCondition(ref reader), reader.ReadUInt32());

    internal static PlayWithCondition ReadCondition(ref PacketReader reader)
    {
        var condition = (PlayWithCondition)reader.ReadUInt32();
        if (!Enum.IsDefined(condition))
        {
            reader.Fail(PacketError.UnexpectedValue);
        }

        return condition;
    }

    /// <inheritdoc/>
    private protected override void WriteRest(PacketWriter writer)
    {
        writer.WriteUInt32((uint)Condition);
        writer.WriteUInt32(CharacterId);
    }
}
