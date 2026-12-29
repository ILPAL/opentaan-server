using System.Buffers;

namespace OpenTaan.Protocol.Guilds;

/// <summary>Shows the members of a guild its new notice, in the guild's panel and as a chat line.</summary>
/// <remarks>
/// A client with no guild leaves it aside.
/// </remarks>
/// <param name="Notice">The notice.</param>
[WireClass("PcUpdateGuildMessage")]
public sealed record PcUpdateGuildMessage(string Notice) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PcUpdateGuildMessage>.RegistryId;

    /// <summary>The notice.</summary>
    public string Notice { get; } = Notice ?? throw new ArgumentNullException(nameof(Notice));

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    public static PacketReadResult<PcUpdateGuildMessage> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var notice = reader.ReadUtf16String();
        return reader.Finish(new PcUpdateGuildMessage(notice));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUtf16String(Notice);
    }
}
