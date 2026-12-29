using System.Buffers;

namespace OpenTaan.Protocol.Guilds;

/// <summary>Shows a player its guild, whole, in place of the one its client had.</summary>
/// <remarks>
/// The client finds its own first character among the members, and lets the player do what the
/// rights of that member's group allow. Everything else about the guild needs this first: see
/// <see cref="PcNotifyConnect"/>.
/// </remarks>
/// <param name="Guild">The guild.</param>
[WireClass("PcUpdateGuild")]
public sealed record PcUpdateGuild(GuildInfo Guild) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PcUpdateGuild>.RegistryId;

    /// <summary>The guild.</summary>
    public GuildInfo Guild { get; } = Guild ?? throw new ArgumentNullException(nameof(Guild));

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    public static PacketReadResult<PcUpdateGuild> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);

        // Null only when the read has failed, which Finish reports.
        return GuildInfo.ReadFrom(ref reader) is { } guild
            ? reader.Finish(new PcUpdateGuild(guild))
            : new PacketReadResult<PcUpdateGuild>(null, reader.Error);
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        Guild.WriteTo(writer);
    }
}
