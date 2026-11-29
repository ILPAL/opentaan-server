namespace OpenTaan.Protocol.SoulMates;

/// <summary>A soul mate's relationship data, written inline without a registry id.</summary>
/// <param name="MateId">The mate's character id.</param>
/// <param name="MateLevel">The mate's character level.</param>
/// <param name="MateName">The mate's character name.</param>
/// <param name="RelationshipStartDate">The start date in the client's packed format.</param>
/// <param name="TotalSoulPoints">Lifetime soul points for this relationship.</param>
/// <param name="WeeklySoulPoints">Soul points for this relationship in the current week.</param>
/// <param name="PreviewStageType">The client's preview stage name.</param>
public sealed record SoulMateInfo(
    uint MateId,
    ushort MateLevel,
    string MateName,
    uint RelationshipStartDate,
    uint TotalSoulPoints,
    uint WeeklySoulPoints,
    string PreviewStageType)
{
    internal const int MinimumSize = 6 * sizeof(uint) + sizeof(ushort);
    private static readonly DateOnly DateEpoch = new(1900, 1, 1);

    /// <summary>Packs a UTC date. The low word is days since 1900-01-01 and the high word is four-second ticks since midnight.</summary>
    public static uint PackStartDate(DateTimeOffset moment)
    {
        var utc = moment.UtcDateTime;
        var days = DateOnly.FromDateTime(utc).DayNumber - DateEpoch.DayNumber;
        var ticks = (uint)(utc.TimeOfDay.Ticks / (4 * TimeSpan.TicksPerSecond));
        return (uint)Math.Clamp(days, 0, ushort.MaxValue) | (ticks << 16);
    }

    internal static SoulMateInfo ReadFrom(ref PacketReader reader)
    {
        var id = reader.ReadUInt32();
        var level = reader.ReadUInt16();
        var name = reader.ReadUtf16String();
        var startDate = reader.ReadUInt32();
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
        writer.WriteUInt32(RelationshipStartDate);
        writer.WriteUInt32(TotalSoulPoints);
        writer.WriteUInt32(WeeklySoulPoints);
        writer.WriteUtf16String(PreviewStageType);
    }
}
