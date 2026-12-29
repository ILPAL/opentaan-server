using System.Buffers;

namespace OpenTaan.Protocol.SoulMates;

/// <summary>Requests or confirms an experience and gold soul bonus setting for a selected character.</summary>
/// <remarks>Use <see cref="ForSlot"/> for a server reply. The client may send an uninitialized target character id.</remarks>
[WireClass("PcSoulMate_UpdateBonusSetting")]
public sealed record PcSoulMateUpdateBonusSetting(byte Slot, bool Exp, bool Gold, uint TargetCharacterId, byte Notice) : IPacket
{
    public static uint RegistryId => WireIdentity<PcSoulMateUpdateBonusSetting>.RegistryId;

    /// <summary>Confirms the settings for a valid account slot. The client clears its pending request on this reply.</summary>
    public static PcSoulMateUpdateBonusSetting ForSlot(byte slot, bool exp, bool gold)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(slot, (byte)1);
        return new PcSoulMateUpdateBonusSetting(slot, exp, gold, uint.MaxValue, 0);
    }

    public static PacketReadResult<PcSoulMateUpdateBonusSetting> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var slot = reader.ReadByte();
        var exp = reader.ReadBoolean();
        var gold = reader.ReadBoolean();
        var target = reader.ReadUInt32();
        var notice = reader.ReadByte();
        return reader.Finish(new PcSoulMateUpdateBonusSetting(slot, exp, gold, target, notice));
    }

    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(Slot);
        writer.WriteBoolean(Exp);
        writer.WriteBoolean(Gold);
        writer.WriteUInt32(TargetCharacterId);
        writer.WriteByte(Notice);
    }
}
