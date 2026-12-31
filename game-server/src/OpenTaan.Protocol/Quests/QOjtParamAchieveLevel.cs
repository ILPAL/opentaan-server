namespace OpenTaan.Protocol.Quests;

/// <summary>Reach a given character level.</summary>
[WireClass("QOjtParamAchieveLevel")]
public sealed record QOjtParamAchieveLevel(byte Field08, byte Step, ushort Count, ushort Target, uint Field10, uint Level)
    : QuestObjective(Field08, Step, Count, Target, Field10)
{
    /// <summary>The id that leads it, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<QOjtParamAchieveLevel>.RegistryId;

    /// <inheritdoc/>
    public override byte Kind => 17;

    /// <inheritdoc/>
    private protected override uint KindRegistryId => RegistryId;

    internal static QOjtParamAchieveLevel ReadRest(ref PacketReader reader, in Common common) =>
        new(common.Field08, common.Step, common.Count, common.Target, common.Field10, reader.ReadUInt32());

    /// <inheritdoc/>
    private protected override void WriteRest(PacketWriter writer) => writer.WriteUInt32(Level);
}
