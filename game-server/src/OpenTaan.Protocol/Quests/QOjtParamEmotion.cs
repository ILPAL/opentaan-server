namespace OpenTaan.Protocol.Quests;

/// <summary>Have <see cref="Players"/> characters in the waiting room show the same emotion.</summary>
/// <remarks>The client keeps <see cref="Field14"/> but never uses it.</remarks>
[WireClass("QOjtParamEmotion")]
public sealed record QOjtParamEmotion(byte Field08, byte Step, ushort Count, ushort Target, uint Field10, ushort Field14, QuestEmotion EmotionId, ushort Players)
    : QuestObjective(Field08, Step, Count, Target, Field10)
{
    /// <summary>The id that leads it, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<QOjtParamEmotion>.RegistryId;

    /// <inheritdoc/>
    public override byte Kind => 12;

    /// <inheritdoc/>
    private protected override uint KindRegistryId => RegistryId;

    internal static QOjtParamEmotion ReadRest(ref PacketReader reader, in Common common) =>
        new(common.Field08, common.Step, common.Count, common.Target, common.Field10, reader.ReadUInt16(), (QuestEmotion)reader.ReadUInt32(), reader.ReadUInt16());

    /// <inheritdoc/>
    private protected override void WriteRest(PacketWriter writer)
    {
        writer.WriteUInt16(Field14);
        writer.WriteUInt32((uint)EmotionId);
        writer.WriteUInt16(Players);
    }
}
