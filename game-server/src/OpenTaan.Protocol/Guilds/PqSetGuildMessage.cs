using System.Buffers;

namespace OpenTaan.Protocol.Guilds;

/// <summary>Asks to change the notice of the player's guild.</summary>
/// <remarks>
/// The client masks its banned words in it first, and asks nothing when the notice is the same.
/// </remarks>
/// <param name="Notice">The new notice.</param>
[WireClass("PqSetGuildMessage")]
public sealed record PqSetGuildMessage(string Notice) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PqSetGuildMessage>.RegistryId;

    /// <summary>The new notice.</summary>
    public string Notice { get; } = Notice ?? throw new ArgumentNullException(nameof(Notice));

    /// <summary>Reads a body the client sent.</summary>
    public static PacketReadResult<PqSetGuildMessage> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var notice = reader.ReadUtf16String();
        return reader.Finish(new PqSetGuildMessage(notice));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUtf16String(Notice);
    }
}
