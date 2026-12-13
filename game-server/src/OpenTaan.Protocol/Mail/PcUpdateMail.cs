using System.Buffers;
using OpenTaan.Protocol.Data;

namespace OpenTaan.Protocol.Mail;

/// <summary>Replaces one selected character's inbox.</summary>
[WireClass("PcUpdateMail")]
public sealed record PcUpdateMail(byte Slot, uint Total, uint Unread, IReadOnlyList<MailInfo> Letters) : IPacket
{
    // The packet id, two counters, the blob's length, the slot, the S header, and the list count.
    public const int EmptyBodySize = sizeof(uint) * 5 + sizeof(byte) + 6;

    public static uint RegistryId => WireIdentity<PcUpdateMail>.RegistryId;

    public static PacketReadResult<PcUpdateMail> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var slot = reader.ReadByte();
        var total = reader.ReadUInt32();
        var unread = reader.ReadUInt32();
        var envelope = reader.ReadCountedBytes();
        if (reader.Error != PacketError.None)
        {
            return new(null, reader.Error);
        }

        // Mail snapshots are written uncompressed. Bound decoded data on the read side as well.
        var error = DataEnvelope.TryUnwrap(envelope, ushort.MaxValue, out var contents);
        if (error != PacketError.None)
        {
            return new(null, error);
        }

        var list = new PacketReader(contents);
        var letters = list.ReadList(MailInfo.MinimumSize, MailInfo.ReadFrom);
        reader.Fail(list.Error);
        if (list.Remaining != 0)
        {
            reader.Fail(PacketError.TrailingBytes);
        }

        return reader.Finish(new PcUpdateMail(slot, total, unread, letters));
    }

    public void Write(IBufferWriter<byte> destination)
    {
        var raw = new ArrayBufferWriter<byte>();
        new PacketWriter(raw).WriteList(Letters, static (list, entry) => entry.WriteTo(list));
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(Slot);
        writer.WriteUInt32(Total);
        writer.WriteUInt32(Unread);
        writer.WriteCountedBytes(DataEnvelope.Wrap(raw.WrittenSpan));
    }
}
