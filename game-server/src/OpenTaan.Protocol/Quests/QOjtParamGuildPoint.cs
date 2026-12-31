namespace OpenTaan.Protocol.Quests;

/// <summary>Earn guild points.</summary>
[WireClass("QOjtParamGuildPoint")]
public sealed record QOjtParamGuildPoint(byte Field08, byte Step, ushort Count, ushort Target, uint Field10)
    : QuestObjective(Field08, Step, Count, Target, Field10)
{
    /// <summary>The id that leads it, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<QOjtParamGuildPoint>.RegistryId;

    /// <inheritdoc/>
    public override byte Kind => 16;

    /// <inheritdoc/>
    private protected override uint KindRegistryId => RegistryId;

    internal static QOjtParamGuildPoint ReadRest(ref PacketReader reader, in Common common) =>
        new(common.Field08, common.Step, common.Count, common.Target, common.Field10);

    /// <inheritdoc/>
    private protected override void WriteRest(PacketWriter writer)
    {
    }
}
