namespace OpenTaan.Protocol.Quests;

/// <summary>Play a match on a given map.</summary>
/// <remarks>Map ids 200 to 203 are the random picks. Above 203 the client reads past its map table.</remarks>
[WireClass("QOjtParamGameMap")]
public sealed record QOjtParamGameMap(byte Field08, byte Step, ushort Count, ushort Target, uint Field10, bool MustWin, ushort MapId)
    : QuestObjective(Field08, Step, Count, Target, Field10)
{
    /// <summary>The id that leads it, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<QOjtParamGameMap>.RegistryId;

    /// <inheritdoc/>
    public override byte Kind => 1;

    /// <inheritdoc/>
    private protected override uint KindRegistryId => RegistryId;

    internal static QOjtParamGameMap ReadRest(ref PacketReader reader, in Common common) =>
        new(common.Field08, common.Step, common.Count, common.Target, common.Field10, reader.ReadBoolean(), reader.ReadUInt16());

    /// <inheritdoc/>
    private protected override void WriteRest(PacketWriter writer)
    {
        writer.WriteBoolean(MustWin);
        writer.WriteUInt16(MapId);
    }
}
