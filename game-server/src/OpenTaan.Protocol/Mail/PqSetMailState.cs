using System.Buffers;

namespace OpenTaan.Protocol.Mail;

/// <summary>Asks to mark a letter read or delete it.</summary>
[WireClass("PqSetMailState")]
public sealed record PqSetMailState(byte Slot, uint MailId, MailState State) : IPacket
{
    public static uint RegistryId => WireIdentity<PqSetMailState>.RegistryId;

    public static PacketReadResult<PqSetMailState> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var slot = reader.ReadByte();
        var mailId = reader.ReadUInt32();
        var state = (MailState)reader.ReadByte();
        return reader.Finish(new PqSetMailState(slot, mailId, state));
    }

    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(Slot);
        writer.WriteUInt32(MailId);
        writer.WriteByte((byte)State);
    }
}
