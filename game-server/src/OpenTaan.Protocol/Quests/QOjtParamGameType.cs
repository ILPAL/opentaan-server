using OpenTaan.Protocol.Rooms;

namespace OpenTaan.Protocol.Quests;

/// <summary>Play a match in a given mode, a <see cref="GameMode"/> or <see cref="AnyMode"/>.</summary>
/// <remarks><see cref="TeamSize"/> is the number of players on each side, or 0 for any size.</remarks>
[WireClass("QOjtParamGameType")]
public sealed record QOjtParamGameType(byte Field08, byte Step, ushort Count, ushort Target, uint Field10, bool MustWin, ushort Mode, byte TeamSize)
    : QuestObjective(Field08, Step, Count, Target, Field10)
{
    /// <summary>A match in any mode counts.</summary>
    public const ushort AnyMode = 100;

    /// <summary>The id that leads it, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<QOjtParamGameType>.RegistryId;

    /// <inheritdoc/>
    public override byte Kind => 3;

    /// <inheritdoc/>
    private protected override uint KindRegistryId => RegistryId;

    internal static QOjtParamGameType ReadRest(ref PacketReader reader, in Common common) =>
        new(common.Field08, common.Step, common.Count, common.Target, common.Field10, reader.ReadBoolean(), reader.ReadUInt16(), reader.ReadByte());

    /// <inheritdoc/>
    private protected override void WriteRest(PacketWriter writer)
    {
        writer.WriteBoolean(MustWin);
        writer.WriteUInt16(Mode);
        writer.WriteByte(TeamSize);
    }
}
