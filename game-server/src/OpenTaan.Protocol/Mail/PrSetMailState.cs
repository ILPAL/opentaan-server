using System.Buffers;

namespace OpenTaan.Protocol.Mail;

/// <summary>Echoes the state request and reports whether it changed the mailbox.</summary>
[WireClass("PrSetMailState")]
public sealed record PrSetMailState(byte Slot, uint MailId, MailState State, bool Changed) : IPacket
{
    public static uint RegistryId => WireIdentity<PrSetMailState>.RegistryId;

    public static PacketReadResult<PrSetMailState> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var slot = reader.ReadByte();
        var mailId = reader.ReadUInt32();
        var state = (MailState)reader.ReadByte();
        var changed = reader.ReadBoolean();
        return reader.Finish(new PrSetMailState(slot, mailId, state, changed));
    }

    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(Slot);
        writer.WriteUInt32(MailId);
        writer.WriteByte((byte)State);
        writer.WriteBoolean(Changed);
    }
}
