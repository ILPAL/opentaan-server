using System.Buffers;

namespace OpenTaan.Protocol.Guilds;

/// <summary>A player's answer to <see cref="PcInvitingGuild"/>.</summary>
/// <remarks>
/// The client waits for nothing after it.
/// </remarks>
/// <param name="GuildId">The guild whose invitation is answered.</param>
/// <param name="Accept">Whether the player joins.</param>
[WireClass("PaInvitingGuild")]
public sealed record PaInvitingGuild(uint GuildId, bool Accept) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PaInvitingGuild>.RegistryId;

    /// <summary>Reads a body the client sent.</summary>
    public static PacketReadResult<PaInvitingGuild> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var guildId = reader.ReadUInt32();
        var accept = reader.ReadBoolean();
        return reader.Finish(new PaInvitingGuild(guildId, accept));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32(GuildId);
        writer.WriteBoolean(Accept);
    }
}
