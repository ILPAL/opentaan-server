namespace OpenTaan.Protocol.SoulMates;

/// <summary>A soul mate's relationship data, written inline without a registry id.</summary>
/// <param name="MateId">The mate's character id.</param>
/// <param name="MateLevel">The mate's character level.</param>
/// <param name="MateName">The mate's character name.</param>
/// <param name="RelationshipStartDate">When the two became soul mates. The client shows its day, and counts the days since then.</param>
/// <param name="TotalSoulPoints">Lifetime soul points for this relationship.</param>
/// <param name="WeeklySoulPoints">Soul points for this relationship in the current week.</param>
/// <param name="PreviewStageType">The client's preview stage name.</param>
public sealed record SoulMateInfo(
    uint MateId,
    ushort MateLevel,
    string MateName,
    GameDateTime RelationshipStartDate,
    uint TotalSoulPoints,
    uint WeeklySoulPoints,
    string PreviewStageType)
{
    internal const int MinimumSize = 6 * sizeof(uint) + sizeof(ushort);

    internal static SoulMateInfo ReadFrom(ref PacketReader reader)
    {
        var id = reader.ReadUInt32();
        var level = reader.ReadUInt16();
        var name = reader.ReadUtf16String();
        var startDate = GameDateTime.ReadFrom(ref reader);
        var total = reader.ReadUInt32();
        var weekly = reader.ReadUInt32();
        var previewStage = reader.ReadUtf16String();
        return new SoulMateInfo(id, level, name, startDate, total, weekly, previewStage);
    }

    internal void WriteTo(PacketWriter writer)
    {
        writer.WriteUInt32(MateId);
        writer.WriteUInt16(MateLevel);
        writer.WriteUtf16String(MateName);
        RelationshipStartDate.WriteTo(writer);
        writer.WriteUInt32(TotalSoulPoints);
        writer.WriteUInt32(WeeklySoulPoints);
        writer.WriteUtf16String(PreviewStageType);
    }
}
