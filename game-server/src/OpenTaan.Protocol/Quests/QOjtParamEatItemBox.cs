namespace OpenTaan.Protocol.Quests;

/// <summary>Catch an item box in the way the quest asks for.</summary>
[WireClass("QOjtParamEatItemBox")]
public sealed record QOjtParamEatItemBox(byte Field08, byte Step, ushort Count, ushort Target, uint Field10, ItemBoxCatch Catch)
    : QuestObjective(Field08, Step, Count, Target, Field10)
{
    /// <summary>The id that leads it, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<QOjtParamEatItemBox>.RegistryId;

    /// <inheritdoc/>
    public override byte Kind => 14;

    /// <inheritdoc/>
    private protected override uint KindRegistryId => RegistryId;

    internal static QOjtParamEatItemBox ReadRest(ref PacketReader reader, in Common common)
    {
        var caught = (ItemBoxCatch)reader.ReadByte();
        if (!Enum.IsDefined(caught))
        {
            reader.Fail(PacketError.UnexpectedValue);
        }

        return new QOjtParamEatItemBox(common.Field08, common.Step, common.Count, common.Target, common.Field10, caught);
    }

    /// <inheritdoc/>
    private protected override void WriteRest(PacketWriter writer) => writer.WriteByte((byte)Catch);
}
