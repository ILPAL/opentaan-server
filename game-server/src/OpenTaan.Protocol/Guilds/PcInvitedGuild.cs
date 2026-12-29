using System.Buffers;

namespace OpenTaan.Protocol.Guilds;

/// <summary>Tells a player how an invitation into a guild ended, as a dialog.</summary>
/// <remarks>
/// The client shows it to whoever it is sent to, the player who invited or the one invited:
/// <see cref="GuildInvitationResult"/> has a wording for each.
/// </remarks>
/// <param name="Result">How the invitation ended.</param>
[WireClass("PcInvitedGuild")]
public sealed record PcInvitedGuild(GuildInvitationResult Result) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PcInvitedGuild>.RegistryId;

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    public static PacketReadResult<PcInvitedGuild> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var result = (GuildInvitationResult)reader.ReadUInt32();
        return reader.Finish(new PcInvitedGuild(result));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32((uint)Result);
    }
}
