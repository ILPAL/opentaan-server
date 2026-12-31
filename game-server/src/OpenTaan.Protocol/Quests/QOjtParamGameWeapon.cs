namespace OpenTaan.Protocol.Quests;

/// <summary>Play a match with a given weapon.</summary>
/// <remarks>The client crashes on a weapon its table lacks.</remarks>
[WireClass("QOjtParamGameWeapon")]
public sealed record QOjtParamGameWeapon(byte Field08, byte Step, ushort Count, ushort Target, uint Field10, bool MustWin, ushort WeaponId)
    : QuestObjective(Field08, Step, Count, Target, Field10)
{
    /// <summary>The id that leads it, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<QOjtParamGameWeapon>.RegistryId;

    /// <inheritdoc/>
    public override byte Kind => 2;

    /// <inheritdoc/>
    private protected override uint KindRegistryId => RegistryId;

    internal static QOjtParamGameWeapon ReadRest(ref PacketReader reader, in Common common) =>
        new(common.Field08, common.Step, common.Count, common.Target, common.Field10, reader.ReadBoolean(), reader.ReadUInt16());

    /// <inheritdoc/>
    private protected override void WriteRest(PacketWriter writer)
    {
        writer.WriteBoolean(MustWin);
        writer.WriteUInt16(WeaponId);
    }
}
