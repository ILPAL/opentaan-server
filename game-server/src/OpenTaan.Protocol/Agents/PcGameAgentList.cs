using System.Buffers;

namespace OpenTaan.Protocol.Agents;

/// <summary>The named endpoints the client uses to open its agent connections.</summary>
[WireClass("PcGameAgentList")]
public sealed record PcGameAgentList(IReadOnlyList<GameAgentEntry> Entries) : IPacket
{
    public static uint RegistryId => WireIdentity<PcGameAgentList>.RegistryId;

    public IReadOnlyList<GameAgentEntry> Entries { get; } = Entries ?? throw new ArgumentNullException(nameof(Entries));

    public static PacketReadResult<PcGameAgentList> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var entries = reader.ReadList(GameAgentEntry.MinimumSize, GameAgentEntry.ReadFrom);
        return reader.Finish(new PcGameAgentList(entries));
    }

    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteList(Entries, static (list, entry) => entry.WriteTo(list));
    }
}
